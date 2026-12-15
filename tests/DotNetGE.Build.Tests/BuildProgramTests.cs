using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

[TestClass]
public sealed class BuildProgramTests
{
    [TestMethod]
    public void The_check_lane_fails_with_a_named_diagnostic_when_an_edge_is_outside_the_allow_list()
    {
        using var repo = new FakeRepo();
        repo.WriteAllowList("""{ "projects": { "DotNetGE.A": { "projects": [], "packages": [] }, "DotNetGE.B": { "projects": [], "packages": [] } } }""");
        repo.AddProject("src", "DotNetGE.A", projectRefs: ["DotNetGE.B"]);
        repo.AddProject("src", "DotNetGE.B");
        var output = new StringWriter();

        var exit = BuildProgram.Run(["check", "--repo", repo.Root], output);

        Assert.AreEqual(1, exit);
        StringAssert.Contains(output.ToString(), "error DNGE0002");
    }

    [TestMethod]
    public void The_check_lane_succeeds_on_the_real_repo()
    {
        var output = new StringWriter();

        var exit = BuildProgram.Run(["check", "--repo", RepoPaths.Root], output);

        Assert.AreEqual(0, exit, output.ToString());
    }

    [TestMethod]
    public void An_unknown_lane_prints_usage_and_fails()
    {
        var output = new StringWriter();

        var exit = BuildProgram.Run(["frobnicate"], output);

        Assert.AreEqual(2, exit);
        StringAssert.Contains(output.ToString(), "Usage:");
    }
}
