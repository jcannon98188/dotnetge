using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace DotNetGE.Testing.Cases;

/// <summary>
/// The command-line front of the runner, shared by every host that runs Cases as a program (a CoreCLR or NativeAOT
/// executable, a Mono WASM app, an out-of-tree implementer's host). A host's <c>Main</c> is one line:
/// <c>return CaseHost.Run(args, GeneratedCases.All, Console.Out);</c>
/// </summary>
/// <remarks>
/// Flags: <c>--expect-count N</c>, <c>--capability TAG</c> (repeatable), <c>--case NAME</c>, <c>--list</c>.
/// Exit codes: 0 every Case passed or was skipped, 1 a Case failed or the run was invalid (count mismatch, unknown or
/// duplicate Case), 2 bad arguments.
/// </remarks>
public static class CaseHost
{
    /// <summary>Runs the Cases as directed by <paramref name="args"/>, writing NDJSON to <paramref name="output"/>, and returns the process exit code.</summary>
    public static int Run(string[] args, IReadOnlyList<Case> cases, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(output);

        int? expected = null;
        string? filter = null;
        var list = false;
        var capabilities = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--list":
                    list = true;
                    break;
                case "--expect-count" when i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var count):
                    expected = count;
                    i++;
                    break;
                case "--capability" when i + 1 < args.Length:
                    capabilities.Add(args[++i]);
                    break;
                case "--case" when i + 1 < args.Length:
                    filter = args[++i];
                    break;
                case "--seed" when i + 1 < args.Length && ulong.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var seed):
                    CaseSeed.Override = seed;
                    i++;
                    break;
                default:
                    CaseRunner.WriteError(output, "bad argument: " + args[i] + " (flags: --expect-count N, --capability TAG, --case NAME, --seed N, --list)");
                    output.Flush();
                    return 2;
            }
        }

        if (list)
        {
            foreach (var @case in cases)
            {
                output.Write(new NdjsonLine("list").String("name", @case.Name).Strings("capabilities", @case.Capabilities).Finish());
                output.Write('\n');
            }

            output.Flush();
            return 0;
        }

        var summary = CaseRunner.Run(cases, new CaseRunOptions { Capabilities = capabilities, ExpectedCount = expected, Filter = filter }, output);
        return summary.Ok ? 0 : 1;
    }
}
