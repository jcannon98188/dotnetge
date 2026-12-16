using System;
using System.Collections.Generic;
using System.Text.Json;

namespace DotNetGE.Build;

/// <summary>
/// What one run of a published browser Launcher in headless Chromium reported: the NDJSON of the driver page (<c>tests/DotNetGE.Launcher.Browser.Smoke/smoke.mjs</c>),
/// which is the Case runner's events plus one <c>browser-run</c> event carrying the Game's placement and the linear memory it reached. The lane applies the budget to
/// the measurement and treats every <see cref="Problems"/> entry as a failed build.
/// </summary>
public sealed record BrowserRun(string? Placement, long LinearMemoryBytes, List<string> Problems)
{
    public static BrowserRun Parse(string ndjson, int expectedCases)
    {
        var problems = new List<string>();
        string? placement = null;
        long memory = 0;
        var finished = false;
        var ok = false;
        var passed = 0;
        var failedCases = 0;
        var skipped = 0;
        foreach (var line in ndjson.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(line);
            }
            catch (JsonException)
            {
                continue; // a stray line of console output is not an event
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("event", out var kind))
                {
                    continue;
                }

                switch (kind.GetString())
                {
                    case "case" when root.TryGetProperty("outcome", out var outcome) && outcome.GetString() == "failed":
                        var message = root.TryGetProperty("message", out var m) ? m.GetString() : "no message";
                        failedCases++;
                        problems.Add($"Case failed: {root.GetProperty("name").GetString()}: {message}");
                        break;
                    case "case" when root.TryGetProperty("outcome", out var skippedOutcome) && skippedOutcome.GetString() == "skipped":
                        // A Case that skips proves nothing: in this lane the browser is there to be run against, so a skip is a failure (ADR 0020).
                        skipped++;
                        problems.Add($"Case skipped: {root.GetProperty("name").GetString()}");
                        break;
                    case "case" when root.TryGetProperty("outcome", out var passedOutcome) && passedOutcome.GetString() == "passed":
                        passed++;
                        break;
                    case "error":
                        problems.Add("run error: " + root.GetProperty("message").GetString());
                        break;
                    case "browser-run":
                        placement = root.TryGetProperty("placement", out var p) ? p.GetString() : null;
                        memory = root.TryGetProperty("linearMemoryBytes", out var bytes) && bytes.TryGetInt64(out var value) ? value : 0;
                        break;
                    case "run-end":
                        finished = true;
                        ok = root.TryGetProperty("ok", out var okValue) && okValue.ValueKind == JsonValueKind.True;
                        break;
                }
            }
        }

        if (!finished)
        {
            problems.Add("the run never finished (no run-end event)");
        }
        else if (!ok && problems.Count == 0)
        {
            problems.Add("the run is not ok");
        }

        // The run must have executed exactly the Cases eng/case-counts.json declares for this Launcher: a driver that registers fewer (or none) and reports ok proves nothing (ADR 0027).
        if (passed + failedCases != expectedCases)
        {
            problems.Add($"expected {expectedCases} Cases but the run executed {passed + failedCases} ({skipped} skipped)");
        }

        if (memory <= 0)
        {
            problems.Add("the run reported no linear memory measurement, so the memory budget could not be checked");
        }

        return new BrowserRun(placement, memory, problems) { Passed = passed };
    }

    /// <summary>How many Cases the run reported as passed.</summary>
    public int Passed { get; init; }
}
