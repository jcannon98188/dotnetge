using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotNetGE.Build;

/// <summary>
/// The Hardware Lane (ADR 0027): the suites <c>eng/case-counts.json</c> marks <c>"hardware": true</c> (the Vulkan Backend's result tests, the image tests, and the
/// Shader Compiler suite with its differential D3D12 execution of DXIL) run on a real GPU. Every host is told to take a hardware adapter and to fail, not skip, when
/// there is none; the lane then reads the adapter each host named from its output and fails when it was a software one, so a green run is evidence of hardware.
/// Reports and a summary naming the commit go to <c>artifacts/hardware</c>, where the workflow attaches them to the run.
/// </summary>
public static partial class HardwareLane
{
    public const string ArtifactsName = "hardware";

    /// <summary>What the lane sets for every host it starts.</summary>
    public static IReadOnlyDictionary<string, string> Environment { get; } = new Dictionary<string, string>
    {
        ["DOTNETGE_REQUIRE_VULKAN"] = "1",
        ["DOTNETGE_VULKAN_ADAPTER"] = "hardware",
        ["DOTNETGE_IMAGE_ADAPTER"] = "hardware",
        ["DOTNETGE_D3D12_ADAPTER"] = "hardware",
    };

    /// <summary>One adapter line a host printed: <c>Vulkan adapter: NAME (Kind).</c> or <c>Image adapter: NAME (Kind).</c></summary>
    public sealed record AdapterLine(string Source, string Name, string Kind)
    {
        public bool IsSoftware => string.Equals(Kind, "Software", StringComparison.OrdinalIgnoreCase);

        public override string ToString() => $"{Name} ({Kind})";
    }

    [GeneratedRegex(@"^(Vulkan|Image) adapter: (?<name>.+) \((?<kind>\w+)\)\.\s*$", RegexOptions.Multiline)]
    private static partial Regex AdapterPattern();

    public static IReadOnlyList<CasesLane.Suite> Suites(string repo) => CasesLane.LoadSuites(repo).Where(s => s.Hardware).ToArray();

    public static IReadOnlyList<AdapterLine> AdapterLines(string output) =>
        AdapterPattern().Matches(output).Select(m => new AdapterLine(m.Groups[1].Value, m.Groups["name"].Value, m.Groups["kind"].Value)).ToArray();

    /// <summary>
    /// The findings for the runs of the hardware suites (the host output of each, by suite name): a suite that drives a Vulkan adapter must have named one, and no
    /// adapter may be a software one. A green Hardware Lane on lavapipe would let a release through on no hardware evidence.
    /// </summary>
    public static IReadOnlyList<Diagnostic> CheckAdapters(IReadOnlyDictionary<string, string> outputBySuite)
    {
        var findings = new List<Diagnostic>();
        foreach (var (suite, output) in outputBySuite)
        {
            var lines = AdapterLines(output);
            if (lines.Count == 0 && suite.Contains("Vulkan", StringComparison.Ordinal))
            {
                findings.Add(new Diagnostic("DNGE0420", $"The {suite} run named no Vulkan adapter, so there is no evidence it ran on a real GPU (ADR 0027)."));
            }

            foreach (var line in lines.Where(l => l.IsSoftware))
            {
                findings.Add(new Diagnostic("DNGE0420", $"The {suite} run used the software adapter {line}. The Hardware Lane needs a real GPU and is never waived (ADR 0027)."));
            }
        }

        return findings;
    }

    /// <summary>The summary the run attaches: the commit, and for each suite its adapters and Case counts.</summary>
    public static string Summary(string commit, IReadOnlyDictionary<string, string> outputBySuite)
    {
        var suites = outputBySuite.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s =>
        {
            var report = CaseReports.Parse(s.Value);
            return new
            {
                name = s.Key,
                adapters = AdapterLines(s.Value).Select(a => a.ToString()).ToArray(),
                passed = report.Cases.Count(c => c.Outcome == "passed"),
                failed = report.Cases.Count(c => c.Outcome == "failed"),
                skipped = report.Cases.Count(c => c.Outcome == "skipped"),
            };
        });
        return JsonSerializer.Serialize(new { commit, suites }, new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Runs the hardware suites on CoreCLR. Returns the number of failures.</summary>
    public static int Run(string repo, string configuration, TextWriter output, Func<string, string?> getEnvironmentVariable)
    {
        var suites = Suites(repo);
        if (suites.Count == 0)
        {
            output.WriteLine($"error: {CasesLane.CountsPath} marks no suite \"hardware\": true.");
            return 1;
        }

        foreach (var (name, value) in Environment)
        {
            System.Environment.SetEnvironmentVariable(name, value);
        }

        var names = suites.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var failures = CasesLane.Run(repo, configuration, ["coreclr"], output, suiteFilter: s => names.Contains(s.Name), artifactsName: ArtifactsName);

        var outputs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var suite in suites)
        {
            var ndjson = Path.Combine(repo, "artifacts", ArtifactsName, suite.Name, $"{suite.Name}.coreclr.ndjson");
            outputs[suite.Name] = File.Exists(ndjson) ? File.ReadAllText(ndjson) : string.Empty;
        }

        var findings = CheckAdapters(outputs);
        foreach (var finding in findings)
        {
            output.WriteLine(finding);
        }

        var commit = getEnvironmentVariable("GITHUB_SHA") ?? Head(repo);
        var summary = Path.Combine(repo, "artifacts", ArtifactsName, "summary.json");
        Directory.CreateDirectory(Path.GetDirectoryName(summary)!);
        File.WriteAllText(summary, Summary(commit, outputs));
        output.WriteLine($"Hardware Lane summary for {commit}: {Path.GetRelativePath(repo, summary)}");
        output.WriteLine(failures + findings.Count == 0 ? "Hardware Lane passed." : $"Hardware Lane failed: {failures} run(s), {findings.Count} adapter finding(s).");
        return failures + findings.Count;
    }

    private static string Head(string repo)
    {
        try
        {
            var psi = new ProcessStartInfo("git", "rev-parse HEAD") { WorkingDirectory = repo, UseShellExecute = false, RedirectStandardOutput = true };
            using var process = Process.Start(psi)!;
            var text = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            return process.ExitCode == 0 && text.Length > 0 ? text : "unknown";
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "unknown";
        }
    }
}
