using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

[TestClass]
public sealed class RepoChecksTests
{
    private const string TwoProjectAllowList = """
        {
          "projects": {
            "DotNetGE.A": { "projects": ["DotNetGE.B"], "packages": [] },
            "DotNetGE.B": { "projects": [], "packages": [] }
          }
        }
        """;

    private static Diagnostic[] Run(FakeRepo repo) => RepoChecks.Run(repo.Root).ToArray();

    [TestMethod]
    public void A_repo_that_matches_its_allow_list_has_no_diagnostics()
    {
        using var repo = new FakeRepo();
        repo.WriteAllowList(TwoProjectAllowList);
        repo.AddProject("src", "DotNetGE.A", projectRefs: ["DotNetGE.B"], readmeAllowed: "`DotNetGE.B`");
        repo.AddProject("src", "DotNetGE.B");

        Assert.IsEmpty(Run(repo));
    }

    [TestMethod]
    public void A_project_missing_from_the_allow_list_is_reported_as_DNGE0001()
    {
        using var repo = new FakeRepo();
        repo.WriteAllowList("""{ "projects": { } }""");
        repo.AddProject("src", "DotNetGE.Stray");

        var d = Run(repo).Single();
        Assert.AreEqual("DNGE0001", d.Id);
        StringAssert.Contains(d.Message, "DotNetGE.Stray");
    }

    [TestMethod]
    public void A_project_reference_outside_the_allow_list_is_reported_as_DNGE0002()
    {
        using var repo = new FakeRepo();
        repo.WriteAllowList("""
            { "projects": {
                "DotNetGE.Animation": { "projects": [], "packages": [] },
                "DotNetGE.Renderer2D": { "projects": [], "packages": [] } } }
            """);
        repo.AddProject("src", "DotNetGE.Animation", projectRefs: ["DotNetGE.Renderer2D"]);
        repo.AddProject("src", "DotNetGE.Renderer2D");

        var d = Run(repo).Single();
        Assert.AreEqual("DNGE0002", d.Id);
        StringAssert.Contains(d.Message, "DotNetGE.Animation");
        StringAssert.Contains(d.Message, "DotNetGE.Renderer2D");
    }

    [TestMethod]
    public void A_package_reference_outside_the_allow_list_is_reported_as_DNGE0003()
    {
        using var repo = new FakeRepo();
        repo.WriteAllowList("""{ "projects": { "DotNetGE.A": { "projects": [], "packages": [] } } }""");
        repo.AddProject("src", "DotNetGE.A", packageRefs: ["Newtonsoft.Json"]);

        var d = Run(repo).Single();
        Assert.AreEqual("DNGE0003", d.Id);
        StringAssert.Contains(d.Message, "Newtonsoft.Json");
    }

    [TestMethod]
    public void A_dependency_cycle_is_reported_as_DNGE0004_even_when_every_edge_is_allowed()
    {
        using var repo = new FakeRepo();
        repo.WriteAllowList("""
            { "projects": {
                "DotNetGE.A": { "projects": ["DotNetGE.B"], "packages": [] },
                "DotNetGE.B": { "projects": ["DotNetGE.A"], "packages": [] } } }
            """);
        repo.AddProject("src", "DotNetGE.A", projectRefs: ["DotNetGE.B"], readmeAllowed: "`DotNetGE.B`");
        repo.AddProject("src", "DotNetGE.B", projectRefs: ["DotNetGE.A"], readmeAllowed: "`DotNetGE.A`");

        var d = Run(repo).Single();
        Assert.AreEqual("DNGE0004", d.Id);
        StringAssert.Contains(d.Message, "DotNetGE.A");
        StringAssert.Contains(d.Message, "DotNetGE.B");
    }

    [TestMethod]
    public void A_project_without_a_README_is_reported_as_DNGE0005()
    {
        using var repo = new FakeRepo();
        repo.WriteAllowList("""{ "projects": { "DotNetGE.A": { "projects": [], "packages": [] } } }""");
        repo.AddProject("src", "DotNetGE.A", readmeAllowed: null);

        Assert.AreEqual("DNGE0005", Run(repo).Single().Id);
    }

    [TestMethod]
    public void A_README_that_disagrees_with_the_allow_list_is_reported_as_DNGE0006()
    {
        using var repo = new FakeRepo();
        repo.WriteAllowList(TwoProjectAllowList);
        repo.AddProject("src", "DotNetGE.A", projectRefs: ["DotNetGE.B"], readmeAllowed: "none");
        repo.AddProject("src", "DotNetGE.B");

        Assert.AreEqual("DNGE0006", Run(repo).Single().Id);
    }

    [TestMethod]
    [DataRow("<RuntimeIdentifier>ios-arm64</RuntimeIdentifier>")]
    [DataRow("<RuntimeIdentifiers>win-x64;android-arm64</RuntimeIdentifiers>")]
    [DataRow("<TargetFramework>net11.0-android</TargetFramework>")]
    [DataRow("<TargetFrameworks>net11.0;net11.0-ios</TargetFrameworks>")]
    public void An_iOS_or_Android_runtime_identifier_or_target_is_reported_as_DNGE0007(string element)
    {
        using var repo = new FakeRepo();
        repo.WriteAllowList("""{ "projects": { "DotNetGE.A": { "projects": [], "packages": [] } } }""");
        repo.AddProject("src", "DotNetGE.A");
        repo.Write("Directory.Build.props", $"<Project><PropertyGroup>{element}</PropertyGroup></Project>");

        Assert.AreEqual("DNGE0007", Run(repo).Single().Id);
    }

    [TestMethod]
    [DataRow("src/DotNetGE.A/DotNetGE.A.csproj")]
    [DataRow("Directory.Build.props")]
    [DataRow("eng/Some.targets")]
    public void A_build_file_other_than_the_dev_launchers_that_allows_AssemblyLoadContext_is_reported_as_DNGE0008(string path)
    {
        using var repo = new FakeRepo();
        repo.WriteAllowList("""{ "projects": { "DotNetGE.A": { "projects": [], "packages": [] } } }""");
        repo.AddProject("src", "DotNetGE.A");
        repo.Write(path, "<Project><PropertyGroup><DotNetGEAllowAssemblyLoadContext>true</DotNetGEAllowAssemblyLoadContext></PropertyGroup></Project>");

        var diagnostic = Run(repo).Single();

        Assert.AreEqual("DNGE0008", diagnostic.Id);
        Assert.AreEqual(path, diagnostic.Path);
    }

    [TestMethod]
    public void The_dev_launcher_may_allow_AssemblyLoadContext()
    {
        using var repo = new FakeRepo();
        repo.WriteAllowList("""{ "projects": { "DotNetGE.Tools.DevLauncher": { "projects": [], "packages": [] } } }""");
        repo.Write(RepoChecks.AssemblyLoadContextProject, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><DotNetGEAllowAssemblyLoadContext>true</DotNetGEAllowAssemblyLoadContext></PropertyGroup></Project>");
        repo.Write("tools/Tools.DevLauncher/README.md", "# DotNetGE.Tools.DevLauncher\n\nAllowed references: none\n");

        CollectionAssert.AreEqual(System.Array.Empty<Diagnostic>(), Run(repo));
    }

    [TestMethod]
    public void A_build_file_that_only_names_the_property_in_a_condition_is_not_an_opt_out()
    {
        using var repo = new FakeRepo();
        repo.WriteAllowList("""{ "projects": { "DotNetGE.A": { "projects": [], "packages": [] } } }""");
        repo.AddProject("src", "DotNetGE.A");
        repo.Write("eng/Some.targets", "<Project><ItemGroup><AdditionalFiles Include=\"x\" Condition=\"'$(DotNetGEAllowAssemblyLoadContext)' != 'true'\" /></ItemGroup></Project>");

        CollectionAssert.AreEqual(System.Array.Empty<Diagnostic>(), Run(repo));
    }

    [TestMethod]
    public void Desktop_and_linux_arm64_runtime_identifiers_are_allowed()
    {
        using var repo = new FakeRepo();
        repo.WriteAllowList("""{ "projects": { "DotNetGE.A": { "projects": [], "packages": [] } } }""");
        repo.AddProject("src", "DotNetGE.A");
        repo.Write("Directory.Build.props", "<Project><PropertyGroup><RuntimeIdentifiers>win-x64;linux-x64;linux-arm64</RuntimeIdentifiers></PropertyGroup></Project>");

        Assert.IsEmpty(Run(repo));
    }

    [TestMethod]
    public void The_real_repo_matches_its_allow_list()
    {
        var diagnostics = RepoChecks.Run(RepoPaths.Root);

        Assert.IsEmpty(diagnostics, string.Join(System.Environment.NewLine, diagnostics));
    }
}
