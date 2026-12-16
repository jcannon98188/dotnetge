using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace DotNetGE.Build;

/// <summary>
/// The Case lane (ADRs 0020 and 0027): runs every suite in <c>eng/case-counts.json</c> on CoreCLR, as a NativeAOT executable and on Mono
/// WASM under Node, passes the expected Case count to each host so a silently missed Case fails the run, and writes NDJSON, TRX and JUnit
/// reports under <c>artifacts/cases</c>.
/// </summary>
public static class CasesLane
{
    public const string CountsPath = "eng/case-counts.json";

    public static readonly IReadOnlyList<string> AllHosts = ["coreclr", "aot", "wasm"];

    /// <summary>
    /// One Case suite of <c>eng/case-counts.json</c>. A CoreCLR-only suite (the Shader Compiler, ADR 0020: build and dev tooling) has no <c>wasmHost</c> and runs on CoreCLR alone.
    /// <paramref name="Hosts"/> restricts the hosts it runs on (null means all of them) and <paramref name="WasmArgs"/> are extra
    /// arguments for the WASM host's launcher; <paramref name="RequiredExecuted"/> says how many Cases must be executed (passed or failed, not skipped) in each scope ("windows", "linux", "hardware", and "wasm" for the Mono WASM host, where a Case may be skipped because a browser has no sockets), and a scope it does not name requires every Case; a suite that only runs on Mono WASM (in a browser) has an empty <paramref name="Host"/>.
    /// </summary>
    public sealed record Suite(string Name, string Host, string? WasmHost, int ExpectedCount, IReadOnlyList<string>? Hosts = null, IReadOnlyList<string>? WasmArgs = null, bool Hardware = false, IReadOnlyDictionary<string, int>? RequiredExecuted = null)
    {
        public bool CoreClrOnly => WasmHost is null;
    }

    public static IReadOnlyList<Suite> LoadSuites(string repo)
    {
        var path = Path.Combine(repo, CountsPath);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.GetProperty("suites").EnumerateArray()
            .Select(s => new Suite(
                s.GetProperty("name").GetString()!,
                s.GetProperty("host").GetString()!,
                s.TryGetProperty("wasmHost", out var wasm) ? wasm.GetString() : null,
                s.GetProperty("expectedCount").GetInt32(),
                StringList(s, "hosts"),
                StringList(s, "wasmArgs"),
                s.TryGetProperty("hardware", out var hardware) && hardware.GetBoolean(),
                s.TryGetProperty("requiredExecuted", out var required) ? required.EnumerateObject().ToDictionary(o => o.Name, o => o.Value.GetInt32()) : null))
            .ToArray();
    }

    /// <summary>
    /// The number of Cases the browser Launcher at <paramref name="project"/> (a path relative to the repo root) must execute, from the <c>browserSuites</c> of <c>eng/case-counts.json</c>
    /// (ADR 0027). These Launchers run in headless Chromium under the browser lane, not under the Case hosts, so their counts sit beside the suites rather than among them.
    /// </summary>
    public static int BrowserExpectedCount(string repo, string project)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo, CountsPath)));
        if (doc.RootElement.TryGetProperty("browserSuites", out var list))
        {
            foreach (var suite in list.EnumerateArray())
            {
                if (suite.GetProperty("project").GetString() == project)
                {
                    return suite.GetProperty("expectedCount").GetInt32();
                }
            }
        }

        throw new FormatException($"{CountsPath} declares no expected Case count for the browser Launcher {project}: add it to \"browserSuites\".");
    }

    /// <summary>The scope a run counts its executed Cases in: the Hardware Lane's own, otherwise the operating system (the Merge Gate's runners differ in which GPU drivers they have).</summary>
    public static string ScopeName(bool hardware, string host = "coreclr") => host == "wasm" ? "wasm" : hardware ? "hardware" : OperatingSystem.IsWindows() ? "windows" : "linux";

    /// <summary>
    /// ADR 0020: a skipped Case did not run, so it is not a pass. Returns why a run of <paramref name="suite"/> executed too few Cases in <paramref name="scope"/>, or null. Failed Cases count as executed (they fail the run on their own);
    /// the minimum is the suite's <c>requiredExecuted</c> for the scope, or every Case when it declares none.
    /// </summary>
    public static string? ExecutedProblem(Suite suite, string scope, int passed, int failed, int skipped)
    {
        var required = suite.RequiredExecuted is { } declared && declared.TryGetValue(scope, out var minimum) ? minimum : suite.ExpectedCount;
        var executed = passed + failed;
        return executed >= required
            ? null
            : $"only {executed} Case(s) were executed in the {scope} scope, at least {required} must be: {skipped} skipped (NOT executed). A skip is not a pass; install what the skipped Cases need, or declare a lower requiredExecuted.{scope} for {suite.Name} in {CountsPath}.";
    }

    /// <summary>The per-run summary line. Skipped Cases are named as not executed so they are never read as passes.</summary>
    public static void WriteSummary(TextWriter output, int passed, int failed, int skipped, string reports) =>
        output.WriteLine($"   {passed} passed, {failed} failed, {skipped} skipped" + (skipped > 0 ? " (NOT executed)" : string.Empty) + $"; reports in {reports}");

    private static IReadOnlyList<string>? StringList(JsonElement suite, string property) =>
        suite.TryGetProperty(property, out var list) ? list.EnumerateArray().Select(e => e.GetString()!).ToArray() : null;

    public static string RuntimeId()
    {
        var arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            var other => throw new PlatformNotSupportedException("No NativeAOT lane for " + other),
        };
        var os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsLinux() ? "linux" : throw new PlatformNotSupportedException("The Merge Gate runs on Windows and Linux (ADR 0027).");
        return os + "-" + arch;
    }

    /// <summary>The Case names in the output of a host run with <c>--list</c>.</summary>
    public static IReadOnlyList<string> ListedNames(string ndjson)
    {
        var names = new List<string>();
        foreach (var line in ndjson.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{'))
            {
                continue; // a plain-text line, such as the adapter a Vulkan or image host names, is not an event
            }

            using var doc = JsonDocument.Parse(line);
            if (doc.RootElement.TryGetProperty("event", out var kind) && kind.GetString() == "list")
            {
                names.Add(doc.RootElement.GetProperty("name").GetString()!);
            }
        }

        return names;
    }

    /// <summary>
    /// Runs the suites on the chosen hosts and returns the number of failed runs. With <paramref name="caseName"/> only the suite that lists that Case runs,
    /// and only that Case; <paramref name="seed"/> forces the seed of a random Case (ADR 0020).
    /// </summary>
    public static int Run(string repo, string configuration, IReadOnlyCollection<string> hosts, TextWriter output, string? caseName = null, ulong? seed = null, Func<Suite, bool>? suiteFilter = null, string artifactsName = "cases", string? scope = null)
    {
        var suites = LoadSuites(repo);
        if (suiteFilter is not null)
        {
            suites = suites.Where(suiteFilter).ToArray();
        }

        if (caseName is not null)
        {
            suites = suites.Where(s => SuiteListsCase(repo, configuration, s, caseName, output)).ToArray();
            if (suites.Count == 0)
            {
                output.WriteLine($"No suite in {CountsPath} lists a Case named {caseName}.");
                return 1;
            }
        }

        scope ??= ScopeName(hardware: false);
        var artifacts = Path.Combine(repo, "artifacts", artifactsName);
        Directory.CreateDirectory(artifacts);
        var failures = 0;

        foreach (var suite in suites)
        {
            foreach (var host in AllHosts.Where(h => hosts.Contains(h) && (suite.Hosts is null || suite.Hosts.Contains(h)) && (!suite.CoreClrOnly || h == "coreclr")))
            {
                output.WriteLine($"== Cases: {suite.Name} on {host} (expecting {suite.ExpectedCount} Cases)");
                output.Flush();
                bool ok;
                try
                {
                    ok = RunHost(repo, configuration, suite, host, artifacts, output, caseName, seed, scope);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or FormatException)
                {
                    output.WriteLine("   " + e.Message);
                    ok = false;
                }

                output.WriteLine(ok ? $"   {suite.Name} on {host}: ok" : $"   {suite.Name} on {host}: FAILED");
                failures += ok ? 0 : 1;
            }
        }

        output.WriteLine(failures == 0 ? "Case lane passed." : $"Case lane failed: {failures} run(s).");
        return failures;
    }

    private static bool SuiteListsCase(string repo, string configuration, Suite suite, string caseName, TextWriter output)
    {
        if (suite.Host.Length == 0)
        {
            return false; // a browser-only suite has no managed host to list
        }

        var hostDir = Path.Combine(repo, suite.Host.Replace('/', Path.DirectorySeparatorChar));
        var dll = Path.Combine(hostDir, "bin", configuration, "net11.0", Path.GetFileName(hostDir) + ".dll");
        var (_, stdout) = Proc.Capture(repo, "dotnet", [dll, "--list"], output);
        return ListedNames(stdout).Contains(caseName);
    }

    private static bool RunHost(string repo, string configuration, Suite suite, string host, string artifacts, TextWriter output, string? caseName, ulong? seed, string scope)
    {
        var work = Path.Combine(artifacts, suite.Name);
        Directory.CreateDirectory(work);
        var expect = new List<string> { "--expect-count", suite.ExpectedCount.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        if (caseName is not null)
        {
            expect.AddRange(["--case", caseName]);
        }

        if (seed is { } forced)
        {
            expect.AddRange(["--seed", forced.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        }

        var hostDir = Path.Combine(repo, suite.Host.Replace('/', Path.DirectorySeparatorChar));
        var hostName = Path.GetFileName(hostDir);
        var wasmArgs = suite.WasmArgs ?? [];
        int exit;
        string stdout;

        switch (host)
        {
            case "coreclr":
            {
                var dll = Path.Combine(hostDir, "bin", configuration, "net11.0", hostName + ".dll");
                (exit, stdout) = Proc.Capture(repo, "dotnet", [dll, .. expect], output);
                break;
            }

            case "aot":
            {
                var publish = Path.Combine(work, "aot");
                if (Proc.Dotnet(repo, output, "publish", hostDir, "-c", "Release", "-r", RuntimeId(), "-p:PublishNativeAot=true", "-o", publish, "-nologo") != 0)
                {
                    return false;
                }

                var exe = Path.Combine(publish, hostName + (OperatingSystem.IsWindows() ? ".exe" : string.Empty));
                (exit, stdout) = Proc.Capture(repo, exe, expect, output);
                break;
            }

            case "wasm":
            {
                var wasmDir = Path.Combine(repo, suite.WasmHost!.Replace('/', Path.DirectorySeparatorChar));
                var publish = Path.Combine(work, "wasm");
                if (Proc.Dotnet(repo, output, "publish", wasmDir, "-c", "Release", "-o", publish, "-nologo") != 0)
                {
                    return false;
                }

                (exit, stdout) = Proc.Capture(repo, "node", [Path.Combine(wasmDir, "main.mjs"), Path.Combine(publish, "wwwroot"), .. wasmArgs, .. expect], output);
                break;
            }

            default:
                throw new ArgumentException("Unknown host " + host);
        }

        var ndjson = Path.Combine(work, $"{suite.Name}.{host}.ndjson");
        File.WriteAllText(ndjson, stdout);
        var report = CaseReports.Parse(stdout);
        var title = $"{suite.Name} on {host}";
        var now = DateTimeOffset.UtcNow;
        Save(CaseReports.ToTrx(report, title, now), Path.Combine(work, $"{suite.Name}.{host}.trx"));
        Save(CaseReports.ToJUnit(report, title, now), Path.Combine(work, $"{suite.Name}.{host}.junit.xml"));

        var problems = new List<string>();
        if (exit != 0)
        {
            problems.Add($"the host exited with code {exit}");
        }

        if (!report.Ok)
        {
            problems.Add("the report is not ok" + (report.Complete ? string.Empty : " (the run never finished)"));
        }

        if (report.Registered != suite.ExpectedCount)
        {
            problems.Add($"expected {suite.ExpectedCount} Cases but the host registered {report.Registered?.ToString() ?? "none"}");
        }

        // A single-Case rerun executes one Case on purpose, so the minimum only applies to a whole-suite run.
        var skippedCases = report.Cases.Count(c => c.Outcome == "skipped");
        if (caseName is null && ExecutedProblem(suite, host == "wasm" ? "wasm" : scope, report.Cases.Count(c => c.Outcome == "passed"), report.Cases.Count(c => c.Outcome == "failed"), skippedCases) is { } notExecuted)
        {
            problems.Add(notExecuted);
        }

        foreach (var error in report.Errors)
        {
            problems.Add("run error: " + error);
        }

        foreach (var failed in report.Cases.Where(c => c.Outcome == "failed"))
        {
            problems.Add($"Case failed: {failed.Name}: {failed.Message} (rerun: {suite.Name} host with --case \"{failed.Name}\")");
        }

        foreach (var problem in problems)
        {
            output.WriteLine("   " + problem);
        }

        WriteSummary(output, report.Cases.Count(c => c.Outcome == "passed"), report.Cases.Count(c => c.Outcome == "failed"), skippedCases, Path.GetRelativePath(repo, work));
        return problems.Count == 0;
    }

    private static void Save(XDocument document, string path) => document.Save(path);
}
