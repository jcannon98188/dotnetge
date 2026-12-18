using System.IO;
using System.Text.RegularExpressions;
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

    [TestMethod]
    public void The_help_text_describes_every_lane_the_program_accepts()
    {
        var output = new StringWriter();

        Assert.AreEqual(0, BuildProgram.Run(["--help"], output));

        foreach (var lane in BuildProgram.Lanes)
        {
            Assert.IsTrue(BuildProgram.IsLane(lane.Name), lane.Name);
            StringAssert.Matches(output.ToString(), new Regex("^  " + Regex.Escape(lane.Name) + @" +\S", RegexOptions.Multiline), "help text of lane " + lane.Name);
        }

        Assert.IsFalse(BuildProgram.IsLane("frobnicate"));
    }

    [TestMethod]
    public void The_README_lists_every_lane_the_program_accepts()
    {
        var readme = File.ReadAllText(Path.Combine(RepoPaths.Root, "README.md"));

        foreach (var lane in BuildProgram.Lanes)
        {
            Assert.IsTrue(Regex.IsMatch(readme, "^- `" + Regex.Escape(lane.Name) + @"(\s[^`]*)?`", RegexOptions.Multiline), "README.md has no lane bullet for " + lane.Name);
        }
    }

    [TestMethod]
    public void The_README_ci_bullet_names_every_stage_of_the_Merge_Gate_lane()
    {
        var readme = File.ReadAllText(Path.Combine(RepoPaths.Root, "README.md"));
        var ci = Regex.Match(readme, "^- `ci`:.*$", RegexOptions.Multiline).Value;

        foreach (var stage in new[] { "test", "cases", "browser", "crate-dash", "stress-3d", "stress-2d", "release", "sample", "check-tolerances" })
        {
            StringAssert.Contains(ci, stage);
        }
    }
}
