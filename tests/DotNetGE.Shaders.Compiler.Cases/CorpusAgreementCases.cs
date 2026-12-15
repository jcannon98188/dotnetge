using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DotNetGE.Shaders.Compiler;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>
/// The corpus gate (ADR 0020): accept and reject verdicts agree with Tint over the WebGPU CTS programs and the project's own programs. The
/// Oracle's verdicts are recorded files under tests/corpus/wgsl (stamped in eng/oracles/recordings.json and drift-checked nightly), so the gate
/// runs without the Oracle. naga is recorded by hand and compared and reported, but it does not gate: it lags Tint on newer WGSL.
/// </summary>
public static class CorpusAgreementCases
{
    private static readonly string[] s_sets = ["own", "cts"];

    [Case]
    public static void Every_corpus_program_has_a_recorded_Tint_and_naga_verdict_and_nothing_else_is_recorded()
    {
        foreach (var set in s_sets)
        {
            var programs = Corpus.Programs(set).Keys.Order(StringComparer.Ordinal).ToArray();
            Assert.True(programs.Length > 0, "the " + set + " corpus is empty");
            Assert.SequenceEqual(programs, Corpus.Tint(set).Keys.Order(StringComparer.Ordinal));
            Assert.SequenceEqual(programs, Corpus.Naga(set).Keys.Order(StringComparer.Ordinal));
        }

        Assert.SequenceEqual(Corpus.Programs("cts").Keys.Order(StringComparer.Ordinal), Corpus.CtsExpectations().Keys.Order(StringComparer.Ordinal));
    }

    [Case]
    public static void The_project_corpus_is_large_enough_to_mean_something()
    {
        Assert.True(Corpus.Programs("own").Count >= 250, "own corpus has " + Corpus.Programs("own").Count + " programs");
        Assert.True(Corpus.Programs("cts").Count >= 3000, "CTS corpus has " + Corpus.Programs("cts").Count + " programs");
        Assert.True(Corpus.Tint("own").Values.Contains("accept") && Corpus.Tint("own").Values.Contains("reject"), "own corpus needs both verdicts");
        Assert.True(Corpus.Tint("cts").Values.Contains("accept") && Corpus.Tint("cts").Values.Contains("reject"), "CTS corpus needs both verdicts");
        Assert.False(Corpus.Tint("own").Values.Concat(Corpus.Tint("cts").Values).Any(v => v is not ("accept" or "reject")), "a recorded Tint verdict is neither accept nor reject");
    }

    [Case]
    public static void The_compiler_agrees_with_Tint_on_every_own_program_except_the_listed_divergences()
    {
        AssertAgreesWithTint("own");
    }

    [Case]
    public static void The_compiler_agrees_with_Tint_on_every_CTS_program_except_the_listed_divergences()
    {
        AssertAgreesWithTint("cts");
    }

    [Case]
    public static void The_divergence_list_only_names_corpus_programs_and_known_categories()
    {
        var known = new HashSet<string>(StringComparer.Ordinal) { "uniformity-analysis", "buffer-type", "tint-accepts-chained-swizzle-assignment" };
        foreach (var (key, category) in Corpus.Divergences())
        {
            var slash = key.IndexOf('/');
            Assert.True(slash > 0, "malformed divergence entry " + key);
            var set = key[..slash];
            Assert.True(Corpus.Programs(set).ContainsKey(key[(slash + 1)..]), "the divergence " + key + " names no corpus program");
            Assert.True(known.Contains(category), "the divergence " + key + " has the unknown category " + category);
        }
    }

    [Case]
    public static void An_own_program_named_ok_is_accepted_and_one_named_bad_is_rejected()
    {
        var wrong = new List<string>();
        foreach (var (name, verdict) in Corpus.Tint("own"))
        {
            var stem = Path.GetFileNameWithoutExtension(name);
            if (stem.EndsWith("-ok", StringComparison.Ordinal) && verdict != "accept") wrong.Add(name + " is named -ok but Tint " + verdict + "s it");
            if (stem.EndsWith("-bad", StringComparison.Ordinal) && verdict != "reject") wrong.Add(name + " is named -bad but Tint " + verdict + "s it");
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Case]
    public static void Every_rejection_carries_a_named_error_from_the_registry()
    {
        var registry = Diagnostics.All.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
        var bad = new List<string>();
        foreach (var set in s_sets)
        {
            foreach (var (name, result) in Corpus.Results(set))
            {
                if (result.Succeeded) continue;
                var errors = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
                if (errors.Length == 0 || errors.Any(e => !registry.Contains(e.Name))) bad.Add(set + "/" + name);
            }
        }

        Assert.True(bad.Count == 0, bad.Count + " rejections lack a registered named error:\n" + string.Join("\n", bad.Take(20)));
    }

    [Case]
    public static void The_naga_recording_matches_the_corpus_bytes_and_the_pinned_version()
    {
        foreach (var set in s_sets)
        {
            foreach (var (name, record) in Corpus.NagaRecords(set))
            {
                Assert.Equal(Corpus.Sha256(Path.Combine(Corpus.Root, set, name)), record.Sha, name + " changed after naga was recorded for it");
                Assert.True(record.Verdict is "accept" or "reject" or "error", name + " has the naga verdict " + record.Verdict);
            }
        }

        Assert.True(File.ReadAllText(Path.Combine(Corpus.Root, "naga.json")).Contains("\"naga-cli\"", StringComparison.Ordinal), "naga.json names no tool");
    }

    [Case]
    public static void Agreement_with_naga_and_with_the_CTS_expectations_is_reported_and_not_worse_than_recorded()
    {
        foreach (var set in s_sets)
        {
            var own = Corpus.Results(set).ToDictionary(p => p.Key, p => p.Value.Succeeded ? "accept" : "reject", StringComparer.Ordinal);
            var naga = Corpus.Naga(set);
            var comparable = naga.Where(p => p.Value != "error").ToArray();
            var agree = comparable.Count(p => own[p.Key] == p.Value);
            Console.WriteLine($"  {set}: the compiler agrees with naga on {agree} of {comparable.Length} programs (naga could not decide {naga.Count - comparable.Length})");
            // naga lags Tint on newer WGSL, so it is not a gate; a floor catches a regression in either side without pretending the two agree.
            var floor = set == "own" ? 0.90 : 0.78;
            Assert.True(agree >= floor * comparable.Length, set + ": agreement with naga fell to " + agree + " of " + comparable.Length);
        }

        var expectations = Corpus.CtsExpectations();
        var tint = Corpus.Tint("cts");
        var results = Corpus.Results("cts");
        var tintAgree = expectations.Count(p => tint[p.Key] == p.Value);
        var ownAgree = expectations.Count(p => (results[p.Key].Succeeded ? "accept" : "reject") == p.Value);
        Console.WriteLine($"  cts: the CTS expectation agrees with Tint on {tintAgree} of {expectations.Count}, with the compiler on {ownAgree}");
        Assert.True(tintAgree >= 0.99 * expectations.Count, "the CTS expectations and Tint disagree on " + (expectations.Count - tintAgree) + " programs");
        Assert.True(ownAgree >= 0.96 * expectations.Count, "the compiler and the CTS expectations disagree on " + (expectations.Count - ownAgree) + " programs");
    }

    private static void AssertAgreesWithTint(string set)
    {
        var tint = Corpus.Tint(set);
        var allowed = Corpus.Divergences().Where(p => p.Key.StartsWith(set + "/", StringComparison.Ordinal)).Select(p => p.Key[(set.Length + 1)..]).ToHashSet(StringComparer.Ordinal);
        var unexpected = new List<string>();
        var stale = new List<string>();
        foreach (var (name, result) in Corpus.Results(set))
        {
            var own = result.Succeeded ? "accept" : "reject";
            var agrees = tint[name] == own;
            if (!agrees && !allowed.Contains(name))
            {
                var first = result.Diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
                unexpected.Add(name + ": Tint " + tint[name] + "s it, the compiler " + own + "s it" + (first is null ? "" : " (" + first.Name + ": " + first.Message + ")"));
            }

            if (agrees && allowed.Contains(name)) stale.Add(name);
        }

        Assert.True(unexpected.Count == 0, unexpected.Count + " " + set + " programs disagree with Tint:\n" + string.Join("\n", unexpected.Take(25)));
        Assert.True(stale.Count == 0, "these programs now agree with Tint, remove them from divergences.txt:\n" + string.Join("\n", stale));
        Console.WriteLine($"  {set}: {tint.Count - allowed.Count} of {tint.Count} programs agree with Tint, {allowed.Count} are listed divergences");
    }

    /// <summary>The recorded corpus, found from the repository root, and the compiler's verdict on each program (computed once per run).</summary>
    private static class Corpus
    {
        private static readonly Dictionary<string, Dictionary<string, string>> s_programs = [];
        private static readonly Dictionary<string, Dictionary<string, CompileResult>> s_results = [];

        public static string Root { get; } = FindRoot();

        private static string FindRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "DotNetGE.slnx"))) return Path.Combine(dir.FullName, "tests", "corpus", "wgsl");
            }

            throw new InvalidOperationException("DotNetGE.slnx was not found above " + AppContext.BaseDirectory);
        }

        /// <summary>The program text by file name. Read as bytes so a byte order mark reaches the compiler, as it reaches Tint.</summary>
        public static Dictionary<string, string> Programs(string set)
        {
            lock (s_programs)
            {
                if (!s_programs.TryGetValue(set, out var programs))
                {
                    programs = Directory.EnumerateFiles(Path.Combine(Root, set), "*.wgsl").ToDictionary(f => Path.GetFileName(f), f => Encoding.UTF8.GetString(File.ReadAllBytes(f)), StringComparer.Ordinal);
                    s_programs[set] = programs;
                }

                return programs;
            }
        }

        public static Dictionary<string, CompileResult> Results(string set)
        {
            lock (s_results)
            {
                if (!s_results.TryGetValue(set, out var results))
                {
                    results = Programs(set).OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => WgslCompiler.Compile(p.Value), StringComparer.Ordinal);
                    s_results[set] = results;
                }

                return results;
            }
        }

        public static Dictionary<string, string> Tint(string set) => ReadVerdicts(set + ".tint.verdicts.txt");

        public static Dictionary<string, string> CtsExpectations() => ReadVerdicts("cts-expectations.txt");

        public static Dictionary<string, string> Naga(string set) => NagaRecords(set).ToDictionary(p => p.Key, p => p.Value.Verdict, StringComparer.Ordinal);

        public static Dictionary<string, (string Verdict, string Sha)> NagaRecords(string set)
        {
            var records = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
            foreach (var line in Lines(set + ".naga.verdicts.txt"))
            {
                var parts = line.Split('\t');
                Assert.Equal(3, parts.Length, "malformed naga record: " + line);
                records.Add(parts[0], (parts[1], parts[2]));
            }

            return records;
        }

        /// <summary>The allow-list of known divergences from Tint, as "set/file" to category.</summary>
        public static Dictionary<string, string> Divergences()
        {
            var rows = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in Lines("divergences.txt"))
            {
                var parts = line.Split('\t');
                Assert.Equal(2, parts.Length, "malformed divergence entry: " + line);
                rows.Add(parts[0], parts[1]);
            }

            return rows;
        }

        /// <summary>The SHA-256 of a program file with line endings normalised to LF, as record-naga.mjs computes it over the file's Latin-1 text.</summary>
        public static string Sha256(string path)
        {
            var latin1 = Encoding.Latin1.GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n", StringComparison.Ordinal);
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.Latin1.GetBytes(latin1)));
        }

        private static Dictionary<string, string> ReadVerdicts(string file)
        {
            var verdicts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in Lines(file))
            {
                var parts = line.Split('\t');
                Assert.True(parts.Length >= 2, "malformed verdict line in " + file + ": " + line);
                verdicts.Add(parts[0], parts[1]);
            }

            return verdicts;
        }

        private static IEnumerable<string> Lines(string file)
        {
            var path = Path.Combine(Root, file);
            Assert.True(File.Exists(path), "the recorded file " + path + " is missing");
            return File.ReadAllLines(path).Where(l => l.Length > 0 && l[0] != '#');
        }
    }
}
