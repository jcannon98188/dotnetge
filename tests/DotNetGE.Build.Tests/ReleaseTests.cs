using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>The release lane's checks: lockstep packing, release notes from fragments and the publish guards (ADR 0030).</summary>
[TestClass]
public sealed class ReleaseTests
{
    private static void Pack(string dir, string id, string version, string[]? deps = null, string? depVersion = null, bool withSymbols = true, bool withLib = true)
    {
        Directory.CreateDirectory(dir);
        var depXml = string.Concat((deps ?? []).Select(d => $"<dependency id=\"{d}\" version=\"{depVersion ?? version}\" />"));
        var nuspec = $"<?xml version=\"1.0\"?><package xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\"><metadata><id>{id}</id><version>{version}</version><dependencies><group targetFramework=\"net11.0\">{depXml}<dependency id=\"Some.Other\" version=\"9.9.9\" /></group></dependencies></metadata></package>";
        using (var zip = ZipFile.Open(Path.Combine(dir, $"{id}.{version}.nupkg"), ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry($"{id}.nuspec").Open()))
            {
                w.Write(nuspec);
            }

            if (withLib)
            {
                zip.CreateEntry("lib/net11.0/" + id + ".dll");
            }
        }

        if (withSymbols && withLib)
        {
            using var zip = ZipFile.Open(Path.Combine(dir, $"{id}.{version}.snupkg"), ZipArchiveMode.Create);
            zip.CreateEntry("lib/net11.0/" + id + ".pdb");
        }
    }

    private static string TempDir() => Path.Combine(Path.GetTempPath(), "dngepk-" + System.Guid.NewGuid().ToString("N"));

    private static string[] Ids(IEnumerable<Diagnostic> diagnostics) => diagnostics.Select(d => d.Id).ToArray();

    [TestMethod]
    public void A_complete_lockstep_pack_verifies()
    {
        var dir = TempDir();
        Pack(dir, "DotNetGE.Core", "0.1.0");
        Pack(dir, "DotNetGE.Rhi", "0.1.0", deps: ["DotNetGE.Core"]);
        Pack(dir, "DotNetGE.Sdk", "0.1.0", withLib: false);

        var diagnostics = PackageVerifier.Verify(dir, "0.1.0", ["DotNetGE.Core", "DotNetGE.Rhi", "DotNetGE.Sdk"]);

        Assert.IsEmpty(diagnostics, string.Join("\n", diagnostics));
    }

    [TestMethod]
    public void A_package_at_a_different_version_breaks_lockstep()
    {
        var dir = TempDir();
        Pack(dir, "DotNetGE.Core", "0.1.0");
        Pack(dir, "DotNetGE.Rhi", "0.1.1");

        var diagnostics = PackageVerifier.Verify(dir, "0.1.0", ["DotNetGE.Core", "DotNetGE.Rhi"]);

        CollectionAssert.AreEqual(new[] { "DNGE0402" }, Ids(diagnostics));
        StringAssert.Contains(diagnostics[0].Message, "DotNetGE.Rhi");
    }

    [TestMethod]
    public void A_missing_or_unexpected_package_is_reported()
    {
        var dir = TempDir();
        Pack(dir, "DotNetGE.Core", "0.1.0");
        Pack(dir, "DotNetGE.Stray", "0.1.0");

        var diagnostics = PackageVerifier.Verify(dir, "0.1.0", ["DotNetGE.Core", "DotNetGE.Rhi"]);

        CollectionAssert.AreEquivalent(new[] { "DNGE0401", "DNGE0402" }, Ids(diagnostics));
    }

    [TestMethod]
    public void An_engine_dependency_that_is_not_pinned_to_the_release_is_reported()
    {
        var dir = TempDir();
        Pack(dir, "DotNetGE.Core", "0.1.0");
        Pack(dir, "DotNetGE.Rhi", "0.1.0", deps: ["DotNetGE.Core"], depVersion: "0.0.1");

        var diagnostics = PackageVerifier.Verify(dir, "0.1.0", ["DotNetGE.Core", "DotNetGE.Rhi"]);

        CollectionAssert.AreEqual(new[] { "DNGE0403" }, Ids(diagnostics));
    }

    [TestMethod]
    public void A_package_with_assemblies_but_no_symbol_package_is_reported()
    {
        var dir = TempDir();
        Pack(dir, "DotNetGE.Core", "0.1.0", withSymbols: false);

        var diagnostics = PackageVerifier.Verify(dir, "0.1.0", ["DotNetGE.Core"]);

        CollectionAssert.AreEqual(new[] { "DNGE0404" }, Ids(diagnostics));
    }

    [TestMethod]
    public void Expected_packages_are_the_projects_under_src()
    {
        using var repo = new FakeRepo();
        repo.AddProject("src", "DotNetGE.Core");
        repo.AddProject("src", "DotNetGE.Rhi");
        repo.AddProject("tests", "DotNetGE.Some.Tests");

        CollectionAssert.AreEqual(new[] { "DotNetGE.Core", "DotNetGE.Rhi" }, PackageVerifier.ExpectedPackages(repo.Root).ToArray());
    }

    [TestMethod]
    public void Release_notes_group_fragments_by_kind_with_spi_changes_in_their_own_section()
    {
        var fragments = new[]
        {
            ChangeFragment.Parse("changes/a.md", "---\nkind: spi\npackages: DotNetGE.Rhi\n---\nBackend.Submit takes a span.\n").Fragment!,
            ChangeFragment.Parse("changes/b.md", "---\nkind: feature\npackages: DotNetGE.Core, DotNetGE.Gui\n---\nAdds World.Count.\n").Fragment!,
            ChangeFragment.Parse("changes/c.md", "---\nkind: breaking\npackages: DotNetGE.Core\n---\nBefore and after.\n\n```csharp\na();\n```\n\n```csharp\nb();\n```\n").Fragment!,
        };

        var notes = ReleaseNotes.Generate("0.2.0", fragments);

        StringAssert.StartsWith(notes, "# DotNetGE 0.2.0");
        var breaking = notes.IndexOf("## Breaking changes", System.StringComparison.Ordinal);
        var features = notes.IndexOf("## Features", System.StringComparison.Ordinal);
        var spi = notes.IndexOf("## SPI changes", System.StringComparison.Ordinal);
        Assert.IsTrue(0 < breaking && breaking < features && features < spi, notes);
        Assert.IsFalse(notes.Contains("## Fixes"), notes);
        StringAssert.Contains(notes, "Adds World.Count.");
        StringAssert.Contains(notes, "DotNetGE.Core, DotNetGE.Gui");
    }

    [TestMethod]
    public void Release_notes_without_fragments_say_so()
    {
        StringAssert.Contains(ReleaseNotes.Generate("0.1.0", []), "No user-visible changes");
    }

    [TestMethod]
    public void A_tag_must_match_the_engine_version_the_repo_is_aiming_at()
    {
        Assert.IsNull(ReleaseLane.CheckVersion("0.1.0", "0.1.0", "v0.1.0"));
        Assert.IsNull(ReleaseLane.CheckVersion("0.1.0", "0.1.0", null));
        Assert.IsNull(ReleaseLane.CheckVersion("0.1.0-nightly.20261215", "0.1.0", null));
        Assert.AreEqual("DNGE0405", ReleaseLane.CheckVersion("0.1.0", "0.1.0", "v0.1.1")!.Id);
        Assert.AreEqual("DNGE0405", ReleaseLane.CheckVersion("0.2.0", "0.1.0", "v0.2.0")!.Id);
        Assert.AreEqual("DNGE0405", ReleaseLane.CheckVersion("banana", "0.1.0", null)!.Id);
    }

    [TestMethod]
    public void Publishing_is_only_possible_from_a_tag_build_in_ci_with_a_short_lived_key()
    {
        var ci = new Dictionary<string, string?> { ["GITHUB_ACTIONS"] = "true", ["GITHUB_REF_TYPE"] = "tag", ["NUGET_API_KEY"] = "short-lived" };

        Assert.IsNull(ReleaseLane.CheckPublishAllowed("0.1.0", ci.GetValueOrDefault));
        Assert.AreEqual("DNGE0406", ReleaseLane.CheckPublishAllowed("0.1.0", new Dictionary<string, string?> { ["NUGET_API_KEY"] = "k" }.GetValueOrDefault)!.Id);
        Assert.AreEqual("DNGE0406", ReleaseLane.CheckPublishAllowed("0.1.0", new Dictionary<string, string?>(ci) { ["GITHUB_REF_TYPE"] = "branch" }.GetValueOrDefault)!.Id);
        Assert.AreEqual("DNGE0406", ReleaseLane.CheckPublishAllowed("0.1.0", new Dictionary<string, string?>(ci) { ["NUGET_API_KEY"] = null }.GetValueOrDefault)!.Id);
        Assert.AreEqual("DNGE0406", ReleaseLane.CheckPublishAllowed("0.1.0-nightly.1", ci.GetValueOrDefault)!.Id);
    }

    private const string RunsJson = """
        { "workflow_runs": [
            { "name": "Merge Gate", "head_sha": "abc", "conclusion": "success" },
            { "name": "Hardware Lane", "head_sha": "abc", "conclusion": "success" },
            { "name": "Hardware Lane", "head_sha": "old", "conclusion": "success" },
            { "name": "Merge Gate", "head_sha": "def", "conclusion": "failure" }
        ] }
        """;

    [TestMethod]
    public void A_release_commit_needs_every_required_workflow_green_on_that_exact_commit()
    {
        string[] required = ["Merge Gate", "Hardware Lane"];

        Assert.IsEmpty(ReleaseGates.Check(RunsJson, "abc", required));

        var diagnostics = ReleaseGates.Check(RunsJson, "def", required);
        CollectionAssert.AreEqual(new[] { "DNGE0407", "DNGE0407" }, Ids(diagnostics));
        StringAssert.Contains(diagnostics[0].Message, "Merge Gate");
        StringAssert.Contains(diagnostics[1].Message, "Hardware Lane");

        Assert.HasCount(1, ReleaseGates.Check("""{ "workflow_runs": [ { "name": "Merge Gate", "head_sha": "abc", "conclusion": "success" } ] }""", "abc", required));
    }
}
