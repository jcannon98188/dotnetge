using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>The decisions of the 3D stress demo's lane that do not need a published build: which project each host builds, what the Launcher is asked to do and what counts as a good run (ADR 0044).</summary>
[TestClass]
public sealed class Stress3DLaneTests
{
    [TestMethod]
    public void The_Windows_Launcher_is_built_for_Windows_and_the_Linux_one_for_Linux()
    {
        Assert.AreEqual("samples/Stress3D/Stress3D.Launcher.Windows", Stress3DLane.DesktopProject("win-x64"));
        Assert.AreEqual("samples/Stress3D/Stress3D.Launcher.Linux", Stress3DLane.DesktopProject("linux-x64"));
        Assert.AreEqual("samples/Stress3D/Stress3D.Launcher.Linux", Stress3DLane.DesktopProject("linux-arm64"));
    }

    [TestMethod]
    public void The_browser_Launcher_is_the_project_the_case_counts_name()
    {
        Assert.AreEqual("samples/Stress3D/Stress3D.Launcher.Browser", Stress3DLane.BrowserProject);
    }

    [TestMethod]
    public void The_Launcher_is_run_headless_for_a_fixed_number_of_Frames_on_a_level_with_a_crowd()
    {
        CollectionAssert.AreEqual(new[] { "--driver", "dummy", "--frames", "120", "--level", "3" }, Stress3DLane.LauncherArguments());
    }

    [TestMethod]
    public void A_Launcher_that_ran_every_Frame_on_the_level_asked_for_with_the_rules_advancing_passes()
    {
        Assert.IsNull(Stress3DLane.CheckLauncherOutput("stress-3d: ran 120 Frames, level 3 (4000 instances, 64 characters), tick 118, 4001 Entities\r\n", 120, 3));
    }

    [TestMethod]
    [DataRow("", "did not print")]
    [DataRow("stress-3d: ran 90 Frames, level 3 (4000 instances, 64 characters), tick 88, 4001 Entities", "ran 90 Frames")]
    [DataRow("stress-3d: ran 120 Frames, level 2 (2000 instances, 32 characters), tick 118, 2001 Entities", "level 2")]
    [DataRow("stress-3d: ran 120 Frames, level 3 (4000 instances, 64 characters), tick 4, 4001 Entities", "rules did not run")]
    [DataRow("stress-3d: ran 120 Frames, level 3 (4000 instances, 64 characters), tick 118, 0 Entities", "no Entities")]
    public void A_Launcher_run_that_did_not_play_is_a_problem(string stdout, string fragment)
    {
        var problem = Stress3DLane.CheckLauncherOutput(stdout, 120, 3);

        Assert.IsNotNull(problem);
        StringAssert.Contains(problem, fragment);
    }

    [TestMethod]
    public void Archives_are_zips_for_Windows_and_the_browser_and_tarballs_for_Linux()
    {
        Assert.AreEqual("Stress3D-0.1.0-rc.1-win-x64.zip", Stress3DLane.ArchiveName("0.1.0-rc.1", "win-x64"));
        Assert.AreEqual("Stress3D-0.1.0-rc.1-linux-x64.tar.gz", Stress3DLane.ArchiveName("0.1.0-rc.1", "linux-x64"));
        Assert.AreEqual("Stress3D-0.1.0-rc.1-browser.zip", Stress3DLane.ArchiveName("0.1.0-rc.1", "browser"));
    }
}
