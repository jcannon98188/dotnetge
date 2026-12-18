using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>The decisions of the 2D stress demo lane that do not need a published build: which project builds on which host, and what counts as a good run (ADR 0045).</summary>
[TestClass]
public sealed class Stress2DLaneTests
{
    private const string Good = "stress-2d: ran 120 Frames, step 1 of 10, 2000 sprites, 311 particles, 100 bodies, 2121 Entities\r\n";

    [TestMethod]
    public void The_Windows_Launcher_is_built_for_Windows_and_the_Linux_one_for_Linux()
    {
        Assert.AreEqual("samples/Stress2D/Stress2D.Launcher.Windows", Stress2DLane.DesktopProject("win-x64"));
        Assert.AreEqual("samples/Stress2D/Stress2D.Launcher.Linux", Stress2DLane.DesktopProject("linux-x64"));
        Assert.AreEqual("samples/Stress2D/Stress2D.Launcher.Linux", Stress2DLane.DesktopProject("linux-arm64"));
        Assert.AreEqual("Stress2D.Launcher.Windows.exe", Stress2DLane.ExecutableName("win-x64"));
        Assert.AreEqual("Stress2D.Launcher.Linux", Stress2DLane.ExecutableName("linux-x64"));
    }

    [TestMethod]
    public void A_Launcher_that_ran_every_Frame_with_the_swarm_the_Particles_and_the_bodies_there_passes()
    {
        Assert.IsNull(Stress2DLane.CheckLauncherOutput(Good, 120));
    }

    [TestMethod]
    [DataRow("", "did not print")]
    [DataRow("stress-2d: ran 90 Frames, step 1 of 10, 2000 sprites, 311 particles, 100 bodies, 2121 Entities", "ran 90 Frames")]
    [DataRow("stress-2d: ran 120 Frames, step 1 of 1, 2000 sprites, 311 particles, 100 bodies, 2121 Entities", "fewer than two steps")]
    [DataRow("stress-2d: ran 120 Frames, step 1 of 10, 0 sprites, 311 particles, 100 bodies, 2121 Entities", "no sprites")]
    [DataRow("stress-2d: ran 120 Frames, step 1 of 10, 2000 sprites, 0 particles, 100 bodies, 2121 Entities", "Emitters did not run")]
    [DataRow("stress-2d: ran 120 Frames, step 1 of 10, 2000 sprites, 311 particles, 0 bodies, 2121 Entities", "no bodies")]
    [DataRow("stress-2d: ran 120 Frames, step 1 of 10, 2000 sprites, 311 particles, 100 bodies, 0 Entities", "no Entities")]
    public void A_Launcher_run_that_did_not_play_is_a_problem(string stdout, string fragment)
    {
        var problem = Stress2DLane.CheckLauncherOutput(stdout, 120);

        Assert.IsNotNull(problem);
        StringAssert.Contains(problem, fragment);
    }

    [TestMethod]
    public void Archives_are_named_for_the_demo_and_are_zips_for_Windows_and_the_browser_and_tarballs_for_Linux()
    {
        Assert.AreEqual("Stress2D-0.1.0-rc.1-win-x64.zip", Stress2DLane.ArchiveName("0.1.0-rc.1", "win-x64"));
        Assert.AreEqual("Stress2D-0.1.0-rc.1-linux-x64.tar.gz", Stress2DLane.ArchiveName("0.1.0-rc.1", "linux-x64"));
        Assert.AreEqual("Stress2D-0.1.0-rc.1-browser.zip", Stress2DLane.ArchiveName("0.1.0-rc.1", "browser"));
    }

    [TestMethod]
    public void The_lane_is_registered_and_the_Case_count_of_its_browser_Launcher_is_declared()
    {
        Assert.IsTrue(BuildProgram.IsLane("stress-2d"));
        Assert.AreEqual(6, CasesLane.BrowserExpectedCount(RepoPaths.Root, Stress2DLane.BrowserProject));
    }
}
