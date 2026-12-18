using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>
/// The release and Merge Gate workflows are thin wrappers over build lanes (ADR 0027); what is worth pinning is their
/// security posture. Trusted publishing (ADR 0030) means no long-lived secret anywhere in them.
/// </summary>
[TestClass]
public sealed partial class ReleaseWorkflowTests
{
    private static string Workflow(string name) => File.ReadAllText(Path.Combine(RepoPaths.Root, ".github", "workflows", name));

    [GeneratedRegex(@"secrets\.(\w+)")]
    private static partial Regex SecretReference();

    [TestMethod]
    public void The_release_workflow_publishes_with_trusted_publishing_and_no_long_lived_secret()
    {
        var release = Workflow("release.yml");

        var secrets = SecretReference().Matches(release).Select(m => m.Groups[1].Value).Distinct().ToArray();
        CollectionAssert.IsSubsetOf(secrets, new[] { "GITHUB_TOKEN" }, "The release workflow may use no secret but the job's own GITHUB_TOKEN: " + string.Join(", ", secrets));
        StringAssert.Contains(release, "id-token: write");
        StringAssert.Contains(release, "NuGet/login@");
        Assert.IsFalse(release.Contains("NUGET_API_KEY: ${{ secrets", System.StringComparison.Ordinal));
    }

    [TestMethod]
    public void Only_the_publish_job_can_mint_an_identity_token_and_only_a_tag_triggers_the_release()
    {
        var release = Workflow("release.yml");

        Assert.HasCount(1, Regex.Matches(release, "id-token: write"), "Exactly one job (publish) may request the OIDC token.");
        Assert.IsGreaterThan(release.IndexOf("publish:", System.StringComparison.Ordinal), release.IndexOf("id-token: write", System.StringComparison.Ordinal));
        StringAssert.Contains(release, "tags: [\"v*\"]");
        Assert.IsFalse(release.Contains("pull_request", System.StringComparison.Ordinal));
        Assert.IsFalse(release.Contains("branches:", System.StringComparison.Ordinal));
    }

    [TestMethod]
    public void The_release_runs_the_release_gates_before_it_builds_and_publishes()
    {
        var release = Workflow("release.yml");

        var gates = release.IndexOf("release-gates", System.StringComparison.Ordinal);
        var publish = release.IndexOf("--publish", System.StringComparison.Ordinal);
        Assert.IsGreaterThan(0, gates);
        Assert.IsGreaterThan(gates, publish);
        StringAssert.Contains(release, "needs: gates");
    }

    [TestMethod]
    public void Only_a_stable_tag_reaches_nuget_and_a_prerelease_tag_makes_a_GitHub_prerelease_of_the_sample_game()
    {
        var release = Workflow("release.yml");

        var publishJob = release[release.IndexOf("\n  publish:", System.StringComparison.Ordinal)..];
        StringAssert.Contains(publishJob, "!contains(github.ref_name, '-')");
        StringAssert.Contains(release, "needs: gates");

        var candidate = release[release.IndexOf("\n  candidate-builds:", System.StringComparison.Ordinal)..release.IndexOf("\n  publish:", System.StringComparison.Ordinal)];
        StringAssert.Contains(candidate, "contains(github.ref_name, '-')");
        StringAssert.Contains(candidate, "crate-dash --tag");
        StringAssert.Contains(candidate, "stress-3d --tag");
        StringAssert.Contains(candidate, "stress-2d --tag");
        StringAssert.Contains(candidate, "--prerelease");
        StringAssert.Contains(candidate, "--verify-tag");
        Assert.IsFalse(candidate.Contains("--publish", System.StringComparison.Ordinal), "A release candidate is never pushed to nuget.org.");
        Assert.IsFalse(candidate.Contains("id-token", System.StringComparison.Ordinal));
    }

    [TestMethod]
    public void The_release_candidate_builds_the_sample_game_on_every_host_the_Merge_Gate_does()
    {
        var release = Workflow("release.yml");
        var gate = Workflow("merge-gate.yml");

        foreach (var os in new[] { "windows-latest", "ubuntu-latest", "ubuntu-24.04-arm" })
        {
            StringAssert.Contains(release, "os: " + os);
            StringAssert.Contains(gate, "os: " + os);
        }

        StringAssert.Contains(release, "dotnet workload install wasm-tools");
    }

    [TestMethod]
    public void The_release_requires_the_merge_gate_and_the_hardware_lane()
    {
        var required = JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(RepoPaths.Root, "eng", "release-gates.json")));

        CollectionAssert.AreEqual(new[] { "Merge Gate", "Hardware Lane" }, required);
    }

    [TestMethod]
    public void The_merge_gate_sees_the_full_history_and_the_pull_requests_base_for_the_fragment_gate()
    {
        var gate = Workflow("merge-gate.yml");

        StringAssert.Contains(gate, "fetch-depth: 0");
        StringAssert.Contains(gate, "DOTNETGE_BASE_REF");
    }
}
