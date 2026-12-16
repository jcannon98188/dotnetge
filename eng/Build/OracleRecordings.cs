using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace DotNetGE.Build;

/// <summary>The result of one Oracle process run.</summary>
/// <remarks><paramref name="Bytes"/> is the exact standard output, which a binary recording stores; a runner of a text Oracle may leave it null.</remarks>
public sealed record OracleRun(int ExitCode, string Output, byte[]? Bytes = null);

/// <summary>How an Oracle tool is run; replaced in tests so no test needs a native tool.</summary>
public interface IOracleRunner
{
    OracleRun Run(string executable, IReadOnlyList<string> args, string workingDirectory);
}

/// <summary>The real runner: starts the tool, captures standard output and enforces a time limit.</summary>
public sealed class ProcessOracleRunner : IOracleRunner
{
    public OracleRun Run(string executable, IReadOnlyList<string> args, string workingDirectory)
    {
        var psi = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start " + executable);
        var stdout = Task.Run(() =>
        {
            using var buffer = new MemoryStream();
            process.StandardOutput.BaseStream.CopyTo(buffer);
            return buffer.ToArray();
        });
        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException($"{Path.GetFileName(executable)} did not finish within two minutes.");
        }

        var bytes = stdout.GetAwaiter().GetResult();
        return new OracleRun(process.ExitCode, new UTF8Encoding(false).GetString(bytes), bytes);
    }
}

/// <summary>
/// Recorded Oracle Outputs (ADR 0020): the stored result of running a native Oracle over a fixed input, committed so a comparison needs no Oracle
/// installed. <c>eng/oracles/recordings.json</c> lists them; <c>oracles record</c> regenerates them and stamps the hashes of the input, the output
/// and the Oracle version; <c>oracles drift</c> (nightly) reruns the live Oracle and fails when a recording has drifted. There is no silent update
/// path: the repo check (<c>DNGE0021</c>) fails when an output was edited by hand, its input changed or the manifest pins a newer Oracle without a re-record.
/// </summary>
public static class OracleRecordings
{
    public const string RelativePath = "eng/oracles/recordings.json";

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private sealed record Recording(string Name, string Oracle, IReadOnlyList<string> Args, string Input, string Output, RecordedStamp? Recorded, bool IsVerdicts = false, string Pattern = "*", bool IsBinary = false);

    private sealed record RecordedStamp(string OracleVersion, string InputSha256, string OutputSha256, int ExitCode);

    /// <summary>Normalises line endings so a recording is the same on Windows and Linux (and under <c>text=auto</c> checkouts).</summary>
    public static string Normalise(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>Regenerates the named recordings (all when <paramref name="names"/> is null) from the live Oracles in the cache. Returns the number of failures.</summary>
    public static int Record(string repo, IReadOnlyCollection<string>? names, IOracleRunner runner, TextWriter output)
    {
        var root = JsonNode.Parse(File.ReadAllText(FullPath(repo, RelativePath)))!;
        var manifest = OracleManifest.Load(repo);
        var failures = 0;
        var all = Load(root);
        foreach (var name in names ?? [])
        {
            if (all.All(r => r.Name != name))
            {
                output.WriteLine($"error: no recording named '{name}' in {RelativePath}.");
                failures++;
            }
        }

        var nodes = root["recordings"]!.AsArray();
        for (var i = 0; i < all.Count; i++)
        {
            var recording = all[i];
            if (names is not null && !names.Contains(recording.Name))
            {
                continue;
            }

            if (!TryLocateTool(repo, manifest, recording.Oracle, output, out var executable, out var version))
            {
                failures++;
                continue;
            }

            var inputPath = FullPath(repo, recording.Input);
            if (!InputExists(recording, inputPath))
            {
                output.WriteLine($"error: recording {recording.Name}: input {recording.Input} does not exist.");
                failures++;
                continue;
            }

            var run = Execute(recording, executable, inputPath, runner);
            var outputPath = FullPath(repo, recording.Output);
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            string outputHash;
            if (recording.IsBinary)
            {
                var bytes = run.Bytes ?? Encoding.UTF8.GetBytes(run.Output);
                File.WriteAllBytes(outputPath, bytes);
                outputHash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            }
            else
            {
                var text = Normalise(run.Output);
                File.WriteAllText(outputPath, text, new UTF8Encoding(false));
                outputHash = HashText(text);
            }

            nodes[i]!["recorded"] = new JsonObject
            {
                ["oracleVersion"] = version,
                ["inputSha256"] = HashInput(recording, inputPath),
                ["outputSha256"] = outputHash,
                ["exitCode"] = run.ExitCode,
            };
            output.WriteLine($"recorded {recording.Name} with {recording.Oracle} {version} (exit code {run.ExitCode}) into {recording.Output}");
        }

        File.WriteAllText(FullPath(repo, RelativePath), root.ToJsonString(WriteOptions) + "\n", new UTF8Encoding(false));
        return failures;
    }

    /// <summary>The offline repo check: every recording exists, is stamped and still matches its input, output and Oracle version (<c>DNGE0021</c>).</summary>
    public static IReadOnlyList<Diagnostic> Check(string repo)
    {
        var path = FullPath(repo, RelativePath);
        if (!File.Exists(path))
        {
            return [];
        }

        var diagnostics = new List<Diagnostic>();
        List<Recording> recordings;
        try
        {
            recordings = Load(JsonNode.Parse(File.ReadAllText(path))!);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or NullReferenceException)
        {
            return [new Diagnostic("DNGE0021", $"{RelativePath} is not a valid recordings file: {e.Message}", RelativePath)];
        }

        var manifest = File.Exists(FullPath(repo, OracleManifest.RelativePath)) ? OracleManifest.Load(repo) : null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in recordings)
        {
            if (!seen.Add(r.Name))
            {
                diagnostics.Add(Bad($"Recording {r.Name} is listed twice (duplicate name)."));
                continue;
            }

            var entry = manifest?.Entries.FirstOrDefault(e => e.Name == r.Oracle);
            if (entry is null)
            {
                diagnostics.Add(Bad($"Recording {r.Name} names Oracle '{r.Oracle}', which is not in {OracleManifest.RelativePath}."));
                continue;
            }

            var hint = $" Run: dotnet run --project eng/Build -- oracles record {r.Name}";
            if (!InputExists(r, FullPath(repo, r.Input)))
            {
                diagnostics.Add(Bad($"Recording {r.Name}: input {r.Input} does not exist."));
                continue;
            }

            if (r.Recorded is null)
            {
                diagnostics.Add(Bad($"Recording {r.Name} has never been recorded." + hint));
                continue;
            }

            if (!File.Exists(FullPath(repo, r.Output)))
            {
                diagnostics.Add(Bad($"Recording {r.Name}: output file {r.Output} does not exist." + hint));
            }
            else if (HashOutput(r, FullPath(repo, r.Output)) != r.Recorded.OutputSha256)
            {
                diagnostics.Add(Bad($"Recording {r.Name}: the output {r.Output} was changed by hand; it may only be regenerated from the live Oracle." + hint));
            }

            if (HashInput(r, FullPath(repo, r.Input)) != r.Recorded.InputSha256)
            {
                diagnostics.Add(Bad($"Recording {r.Name}: the input {r.Input} changed since it was recorded." + hint));
            }

            if (r.Recorded.OracleVersion != entry.Version)
            {
                diagnostics.Add(Bad($"Recording {r.Name} was recorded with {r.Oracle} {r.Recorded.OracleVersion} but the manifest pins {entry.Version}; re-record it and review the diff." + hint));
            }
        }

        return diagnostics;

        static Diagnostic Bad(string message) => new("DNGE0021", message, RelativePath);
    }

    /// <summary>
    /// The scheduled drift check: reruns each live Oracle and compares with the committed recording. A missing Oracle is skipped loudly on a developer
    /// machine and fails in CI. Returns the number of failures.
    /// </summary>
    public static int Drift(string repo, IReadOnlyCollection<string>? names, IOracleRunner runner, bool isCi, TextWriter output)
    {
        var all = Load(JsonNode.Parse(File.ReadAllText(FullPath(repo, RelativePath)))!);
        var manifest = OracleManifest.Load(repo);
        var failures = 0;
        foreach (var name in names ?? [])
        {
            if (all.All(r => r.Name != name))
            {
                output.WriteLine($"error: no recording named '{name}' in {RelativePath}.");
                failures++;
            }
        }

        foreach (var recording in all.Where(r => names is null || names.Contains(r.Name)))
        {
            var located = new StringWriter();
            if (!TryLocateTool(repo, manifest, recording.Oracle, located, out var executable, out _))
            {
                if (isCi)
                {
                    output.Write(located);
                    output.WriteLine($"error: recording {recording.Name}: a missing Oracle fails CI (ADR 0020).");
                    failures++;
                }
                else
                {
                    output.WriteLine($"SKIPPED drift check of {recording.Name}: Oracle {recording.Oracle} is not in the cache. Fetch it with: dotnet run --project eng/Build -- oracles fetch");
                }

                continue;
            }

            if (recording.Recorded is null)
            {
                output.WriteLine($"error: recording {recording.Name} has never been recorded. Run: dotnet run --project eng/Build -- oracles record {recording.Name}");
                failures++;
                continue;
            }

            var inputPath = FullPath(repo, recording.Input);
            var run = Execute(recording, executable, inputPath, runner);
            string? problem;
            if (run.ExitCode != recording.Recorded.ExitCode)
            {
                problem = $"exit code is {run.ExitCode} but {recording.Recorded.ExitCode} was recorded";
            }
            else if (recording.IsBinary)
            {
                problem = FirstByteDifference(File.ReadAllBytes(FullPath(repo, recording.Output)), run.Bytes ?? Encoding.UTF8.GetBytes(run.Output));
            }
            else
            {
                var live = Normalise(run.Output);
                var committed = Normalise(File.ReadAllText(FullPath(repo, recording.Output)));
                problem = live != committed ? FirstDifference(committed, live) : null;
            }

            if (problem is null)
            {
                output.WriteLine($"recording {recording.Name}: no drift ({recording.Oracle} {recording.Recorded.OracleVersion}).");
                continue;
            }

            output.WriteLine($"error: recording {recording.Name} has drifted from the live {recording.Oracle}: {problem}.");
            output.WriteLine($"  If the change is intended, regenerate and review the diff: dotnet run --project eng/Build -- oracles record {recording.Name}");
            failures++;
        }

        output.WriteLine(failures == 0 ? "Oracle drift check passed." : $"Oracle drift check failed: {failures} recording(s).");
        return failures;
    }

    private static string? FirstByteDifference(byte[] recorded, byte[] live)
    {
        for (var i = 0; i < Math.Max(recorded.Length, live.Length); i++)
        {
            var x = i < recorded.Length ? recorded[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture) : "end";
            var y = i < live.Length ? live[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture) : "end";
            if (x != y)
            {
                return $"first difference at byte {i}: recorded {x} but live {y} ({recorded.Length} bytes recorded, {live.Length} live)";
            }
        }

        return null;
    }

    /// <summary>The hash of a recorded output: the exact bytes of a binary recording, else the normalised text.</summary>
    private static string HashOutput(Recording recording, string path) =>
        recording.IsBinary ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) : HashText(Normalise(File.ReadAllText(path)));

    private static string FirstDifference(string recorded, string live)
    {
        var a = recorded.Split('\n');
        var b = live.Split('\n');
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var x = i < a.Length ? a[i] : "<end of output>";
            var y = i < b.Length ? b[i] : "<end of output>";
            if (x != y)
            {
                return $"first difference at line {i + 1}: recorded '{x}' but live '{y}'";
            }
        }

        return "the output differs";
    }

    private static IReadOnlyList<string> Arguments(Recording recording, string inputPath) =>
        recording.Args.Select(a => a.Replace("{input}", Path.GetFileName(inputPath), StringComparison.Ordinal)).ToArray();

    private static bool InputExists(Recording recording, string inputPath) => recording.IsVerdicts ? Directory.Exists(inputPath) : File.Exists(inputPath);

    private static IReadOnlyList<string> InputFiles(Recording recording, string directory) =>
        Directory.EnumerateFiles(directory, recording.Pattern, SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal).ToArray();

    /// <summary>The hash of a recording input: the normalised file, or for a verdicts recording the sorted list of file names with their hashes.</summary>
    private static string HashInput(Recording recording, string inputPath) =>
        recording.IsVerdicts
            ? HashText(string.Concat(InputFiles(recording, inputPath).Select(file => Path.GetFileName(file) + "\t" + HashFile(file) + "\n")))
            : recording.IsBinary ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(inputPath))) : HashFile(inputPath);

    /// <summary>
    /// Runs the Oracle for a recording. A verdicts recording runs it once per file of the input directory and records one line per file:
    /// <c>name TAB accept</c> for exit code 0, <c>name TAB reject</c> for exit code 1 and <c>name TAB error</c> for anything else (a crash is not a verdict).
    /// </summary>
    private static OracleRun Execute(Recording recording, string executable, string inputPath, IOracleRunner runner)
    {
        if (!recording.IsVerdicts)
        {
            return runner.Run(executable, Arguments(recording, inputPath), Path.GetDirectoryName(inputPath)!);
        }

        var text = new StringBuilder();
        foreach (var file in InputFiles(recording, inputPath))
        {
            var run = runner.Run(executable, Arguments(recording, file), inputPath);
            text.Append(Path.GetFileName(file)).Append('\t').Append(run.ExitCode switch { 0 => "accept", 1 => "reject", _ => "error" }).Append('\n');
        }

        return new OracleRun(0, text.ToString());
    }

    private static bool TryLocateTool(string repo, OracleManifest manifest, string oracle, TextWriter output, out string executable, out string version)
    {
        executable = string.Empty;
        version = string.Empty;
        var entry = manifest.Entries.FirstOrDefault(e => e.Name == oracle);
        if (entry is null)
        {
            output.WriteLine($"error: Oracle '{oracle}' is not in {OracleManifest.RelativePath}.");
            return false;
        }

        var dir = Path.Combine(OracleFetcher.CacheRoot(repo), oracle);
        var marker = Path.Combine(dir, OracleFetcher.MarkerFile);
        if (!File.Exists(marker))
        {
            output.WriteLine($"error: Oracle {oracle} is not in the cache. Fetch it with: dotnet run --project eng/Build -- oracles fetch {oracle}");
            return false;
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(marker));
        var cached = doc.RootElement.GetProperty("version").GetString();
        if (cached != entry.Version)
        {
            output.WriteLine($"error: the cache holds {oracle} {cached} but the manifest pins {entry.Version}. Fetch it with: dotnet run --project eng/Build -- oracles fetch {oracle}");
            return false;
        }

        if (!doc.RootElement.TryGetProperty("executable", out var exe))
        {
            output.WriteLine($"error: Oracle {oracle} is a corpus, not a tool, so it cannot produce a recording.");
            return false;
        }

        executable = Path.Combine(dir, exe.GetString()!.Replace('/', Path.DirectorySeparatorChar));
        version = entry.Version;
        return true;
    }

    private static List<Recording> Load(JsonNode root) =>
        root["recordings"]!.AsArray().Select(n => n!.AsObject()).Select(o => new Recording(
            o["name"]!.GetValue<string>(),
            o["oracle"]!.GetValue<string>(),
            o["args"]!.AsArray().Select(a => a!.GetValue<string>()).ToArray(),
            o["input"]!.GetValue<string>(),
            o["output"]!.GetValue<string>(),
            o["recorded"] is JsonObject r
                ? new RecordedStamp(r["oracleVersion"]!.GetValue<string>(), r["inputSha256"]!.GetValue<string>(), r["outputSha256"]!.GetValue<string>(), r["exitCode"]!.GetValue<int>())
                : null,
            o["mode"]?.GetValue<string>() == "verdicts",
            o["pattern"]?.GetValue<string>() ?? "*",
            o["mode"]?.GetValue<string>() == "binary")).ToList();

    private static string FullPath(string repo, string relative) => Path.Combine(repo, relative.Replace('/', Path.DirectorySeparatorChar));

    private static string HashText(string normalisedText) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalisedText)));

    private static string HashFile(string path) => HashText(Normalise(File.ReadAllText(path)));
}
