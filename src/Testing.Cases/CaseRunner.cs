using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace DotNetGE.Testing.Cases;

/// <summary>How one Case ended.</summary>
public enum CaseOutcome
{
    /// <summary>The body returned.</summary>
    Passed,

    /// <summary>The body threw.</summary>
    Failed,

    /// <summary>The host does not advertise a capability the Case requires.</summary>
    Skipped,
}

/// <summary>The result of running one Case. <see cref="Detail"/> is the full exception text for failures that are not assertion failures.</summary>
/// <remarks><see cref="Seed"/> is set when the Case drew one from <see cref="CaseSeed"/>; <see cref="Rerun"/> (the one-line command that reruns that seed) when such a Case failed.</remarks>
public readonly record struct CaseResult(string Name, CaseOutcome Outcome, string? Message, string? Detail, double DurationMs, ulong? Seed = null, string? Rerun = null);

/// <summary>What a run should do.</summary>
public sealed class CaseRunOptions
{
    /// <summary>The capability tags this host advertises. A Case needing a tag outside this set is skipped.</summary>
    public IReadOnlyCollection<string> Capabilities { get; init; } = [];

    /// <summary>When set, the run fails if the registry does not hold exactly this many Cases, so a silently missed Case cannot pass (ADR 0020).</summary>
    public int? ExpectedCount { get; init; }

    /// <summary>When set, only the Case with exactly this name runs. The expected-count check still applies to the whole registry.</summary>
    public string? Filter { get; init; }
}

/// <summary>The totals of a run. <see cref="Ok"/> is false when any Case failed or the run itself was invalid.</summary>
public sealed record CaseRunSummary(int Registered, int Total, int Passed, int Failed, int Skipped, bool CountMismatch, bool Ok);

/// <summary>
/// The minimal runner: executes Cases on any host (CoreCLR, NativeAOT, Mono WASM or an SPI implementer's own) and
/// reports one JSON object per line (NDJSON). Event shapes are documented in the project README.
/// </summary>
public static class CaseRunner
{
    /// <summary>Runs one Case and returns its result. Never throws for a failing Case.</summary>
    public static CaseResult Execute(Case @case, IReadOnlyCollection<string> capabilities)
    {
        ArgumentNullException.ThrowIfNull(@case);
        ArgumentNullException.ThrowIfNull(capabilities);

        var missing = new List<string>();
        foreach (var required in @case.Capabilities)
        {
            if (!Contains(capabilities, required))
            {
                missing.Add(required);
            }
        }

        if (missing.Count > 0)
        {
            return new CaseResult(@case.Name, CaseOutcome.Skipped, "requires capability: " + string.Join(", ", missing), null, 0);
        }

        var scope = CaseSeed.Begin(@case.Name);
        try
        {
            var result = ExecuteBody(@case);
            if (scope.Seed is not { } seed)
            {
                return result;
            }

            if (result.Outcome != CaseOutcome.Failed)
            {
                return result with { Seed = seed };
            }

            var rerun = CaseSeed.RerunCommand(@case.Name, seed);
            return result with { Message = result.Message + $" [seed {seed.ToString(CultureInfo.InvariantCulture)}; rerun: {rerun}]", Seed = seed, Rerun = rerun };
        }
        finally
        {
            CaseSeed.End(scope);
        }
    }

    private static CaseResult ExecuteBody(Case @case)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            @case.Body();
            return new CaseResult(@case.Name, CaseOutcome.Passed, null, null, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        catch (CaseSkippedException e)
        {
            return new CaseResult(@case.Name, CaseOutcome.Skipped, e.Message, null, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        catch (CaseAssertionException e)
        {
            return new CaseResult(@case.Name, CaseOutcome.Failed, e.Message, null, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        catch (Exception e)
        {
            return new CaseResult(@case.Name, CaseOutcome.Failed, Describe(e), e.ToString(), Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }

    /// <summary>Runs the Cases in order and writes the NDJSON report to <paramref name="ndjson"/>.</summary>
    public static CaseRunSummary Run(IReadOnlyList<Case> cases, CaseRunOptions options, TextWriter ndjson)
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(ndjson);

        var ok = true;
        var countMismatch = options.ExpectedCount is { } expected && expected != cases.Count;

        var start = new NdjsonLine("run-start").Number("registered", cases.Count);
        if (options.ExpectedCount is { } expectedCount)
        {
            start.Number("expected", expectedCount);
        }

        Write(ndjson, start);

        if (countMismatch)
        {
            ok = false;
            WriteError(ndjson, $"expected {options.ExpectedCount} Cases but {cases.Count} are registered");
        }

        var duplicate = FirstDuplicateName(cases);
        if (duplicate is not null)
        {
            ok = false;
            WriteError(ndjson, $"duplicate Case name: {duplicate}");
        }

        var selected = new List<Case>();
        foreach (var @case in cases)
        {
            if (options.Filter is null || string.Equals(@case.Name, options.Filter, StringComparison.Ordinal))
            {
                selected.Add(@case);
            }
        }

        if (options.Filter is not null && selected.Count == 0)
        {
            ok = false;
            WriteError(ndjson, $"no Case is named {options.Filter}");
        }

        int passed = 0, failed = 0, skipped = 0;
        foreach (var @case in selected)
        {
            var result = Execute(@case, options.Capabilities);
            switch (result.Outcome)
            {
                case CaseOutcome.Passed:
                    passed++;
                    break;
                case CaseOutcome.Failed:
                    failed++;
                    break;
                default:
                    skipped++;
                    break;
            }

            var line = new NdjsonLine("case").String("name", result.Name).Strings("capabilities", @case.Capabilities)
                .String("outcome", result.Outcome switch { CaseOutcome.Passed => "passed", CaseOutcome.Failed => "failed", _ => "skipped" })
                .Fixed("durationMs", result.DurationMs);
            if (result.Seed is { } seed)
            {
                // A string, not a number: a 64-bit seed does not survive a JSON reader that parses numbers as doubles.
                line.String("seed", seed.ToString(CultureInfo.InvariantCulture));
            }

            if (result.Rerun is not null)
            {
                line.String("rerun", result.Rerun);
            }

            if (result.Message is not null)
            {
                line.String("message", result.Message);
            }

            if (result.Detail is not null)
            {
                line.String("detail", result.Detail);
            }

            Write(ndjson, line);
        }

        ok &= failed == 0;
        Write(
            ndjson,
            new NdjsonLine("run-end").Number("total", selected.Count).Number("passed", passed).Number("failed", failed).Number("skipped", skipped).Bool("ok", ok));
        ndjson.Flush();
        return new CaseRunSummary(cases.Count, selected.Count, passed, failed, skipped, countMismatch, ok);
    }

    /// <summary>The first line of an exception, type and message, without its stack trace. Type.Name is a reflection member, so the text of ToString is used.</summary>
    internal static string Describe(Exception exception)
    {
        var text = exception.ToString();
        var stack = text.IndexOf("\n   at ", StringComparison.Ordinal);
        return stack < 0 ? text : text.Substring(0, stack).TrimEnd();
    }

    internal static void WriteError(TextWriter ndjson, string message) => Write(ndjson, new NdjsonLine("error").String("message", message));

    private static void Write(TextWriter ndjson, NdjsonLine line)
    {
        ndjson.Write(line.Finish());
        ndjson.Write('\n');
    }

    private static bool Contains(IReadOnlyCollection<string> set, string value)
    {
        foreach (var item in set)
        {
            if (string.Equals(item, value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string? FirstDuplicateName(IReadOnlyList<Case> cases)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var @case in cases)
        {
            if (!seen.Add(@case.Name))
            {
                return @case.Name;
            }
        }

        return null;
    }
}
