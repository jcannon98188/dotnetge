using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DotNetGE.Build;

/// <summary>
/// The release preconditions of ADR 0027 that CI can see: each required workflow (the Merge Gate and the self-hosted Hardware Lane)
/// has a successful run on the exact release commit. The hardware results are never waived. The input is the JSON of
/// GitHub's "list workflow runs" API for the commit, so the check itself is testable without a network.
/// </summary>
public static class ReleaseGates
{
    public const string RequiredWorkflowsPath = "eng/release-gates.json";

    public static IReadOnlyList<Diagnostic> Check(string runsJson, string sha, IReadOnlyCollection<string> requiredWorkflows)
    {
        using var doc = JsonDocument.Parse(runsJson);
        var runs = doc.RootElement.GetProperty("workflow_runs").EnumerateArray()
            .Where(r => r.GetProperty("head_sha").GetString() == sha)
            .Select(r => (Name: r.GetProperty("name").GetString(), Conclusion: r.GetProperty("conclusion").GetString()))
            .ToArray();

        return requiredWorkflows
            .Where(w => !runs.Any(r => r.Name == w && r.Conclusion == "success"))
            .Select(w => new Diagnostic("DNGE0407", $"The release commit {sha} has no successful '{w}' run. A release needs it green on this exact commit (ADR 0027)."))
            .ToArray();
    }
}
