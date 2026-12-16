using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>The decisions of the sample game lane that do not need a published build: which host builds what, and what counts as a good run (ADR 0029).</summary>
[TestClass]
public sealed class CrateDashLaneTests
{
    [TestMethod]
    [DataRow(true, false, Architecture.X64, "win-x64")]
    [DataRow(false, true, Architecture.X64, "linux-x64")]
    [DataRow(false, true, Architecture.Arm64, "linux-arm64")]
    public void A_host_builds_the_desktop_Launcher_of_its_own_runtime(bool windows, bool linux, Architecture architecture, string expected)
    {
        Assert.AreEqual(expected, CrateDashLane.HostRid(windows, linux, architecture));
    }

    [TestMethod]
    public void A_host_with_no_desktop_Launcher_is_recognised()
    {
        Assert.IsNull(CrateDashLane.HostRid(windows: true, linux: false, Architecture.Arm64));
        Assert.IsNull(CrateDashLane.HostRid(windows: false, linux: false, Architecture.X64));
    }

    [TestMethod]
    public void The_Windows_Launcher_is_built_for_Windows_and_the_Linux_one_for_Linux()
    {
        Assert.AreEqual("samples/CrateDash/CrateDash.Launcher.Windows", CrateDashLane.DesktopProject("win-x64"));
        Assert.AreEqual("samples/CrateDash/CrateDash.Launcher.Linux", CrateDashLane.DesktopProject("linux-x64"));
        Assert.AreEqual("samples/CrateDash/CrateDash.Launcher.Linux", CrateDashLane.DesktopProject("linux-arm64"));
    }

    [TestMethod]
    public void Only_hosts_where_the_build_has_an_SDL3_library_run_the_desktop_Launcher()
    {
        Assert.AreEqual("SDL3.dll", CrateDashLane.SdlLibrary("win-x64"));
        Assert.AreEqual("libSDL3.so.0", CrateDashLane.SdlLibrary("linux-x64"));
        Assert.IsNull(CrateDashLane.SdlLibrary("linux-arm64"));
    }

    [TestMethod]
    public void The_publish_switches_NativeAOT_on_for_the_runtime_asked_for()
    {
        var arguments = CrateDashLane.PublishArguments("samples/CrateDash/CrateDash.Server", "linux-x64", "out");

        CollectionAssert.AreEqual(new[] { "publish", "samples/CrateDash/CrateDash.Server", "-c", "Release", "-r", "linux-x64", "-p:PublishNativeAot=true", "-o", "out", "-nologo" }, arguments);
    }

    [TestMethod]
    public void A_Launcher_that_ran_every_Frame_with_the_rules_advancing_passes()
    {
        Assert.IsNull(CrateDashLane.CheckLauncherOutput("crate-dash: ran 120 Frames, round tick 98, 13 Entities\r\n", 120));
    }

    [TestMethod]
    [DataRow("", "did not print")]
    [DataRow("crate-dash: ran 90 Frames, round tick 98, 13 Entities", "ran 90 Frames")]
    [DataRow("crate-dash: ran 120 Frames, round tick 3, 13 Entities", "rules did not run")]
    [DataRow("crate-dash: ran 120 Frames, round tick 98, 0 Entities", "no Entities")]
    public void A_Launcher_run_that_did_not_play_is_a_problem(string stdout, string fragment)
    {
        var problem = CrateDashLane.CheckLauncherOutput(stdout, 120);

        Assert.IsNotNull(problem);
        StringAssert.Contains(problem, fragment);
    }

    [TestMethod]
    public void The_Server_self_test_must_report_success_over_the_transport_it_was_asked_for()
    {
        Assert.IsNull(CrateDashLane.CheckServerOutput("crate-dash-server: self-test ok over Udp: the Client drove the Hero 3.1 m", "Udp"));
        Assert.IsNotNull(CrateDashLane.CheckServerOutput("crate-dash-server: self-test ok over Udp: the Client drove the Hero 3.1 m", "WebSocket"));
        Assert.IsNotNull(CrateDashLane.CheckServerOutput(string.Empty, "Udp"));
    }

    [TestMethod]
    public void Archives_are_zips_for_Windows_and_the_browser_and_tarballs_for_Linux()
    {
        Assert.AreEqual("CrateDash-0.1.0-rc.1-win-x64.zip", CrateDashLane.ArchiveName("0.1.0-rc.1", "win-x64"));
        Assert.AreEqual("CrateDash-0.1.0-rc.1-linux-x64.tar.gz", CrateDashLane.ArchiveName("0.1.0-rc.1", "linux-x64"));
        Assert.AreEqual("CrateDash-0.1.0-rc.1-browser.zip", CrateDashLane.ArchiveName("0.1.0-rc.1", "browser"));
    }

    [TestMethod]
    public void The_archive_version_is_the_explicit_one_then_the_tags_then_the_Engine_Version()
    {
        static string? None(string _) => null;
        string? Tag(string name) => name switch { "GITHUB_REF_TYPE" => "tag", "GITHUB_REF_NAME" => "v0.1.0-rc.2", _ => null };

        Assert.AreEqual("0.1.0", CrateDashLane.ResolveVersion(new ReleaseOptions(), "0.1.0", None));
        Assert.AreEqual("0.1.0-rc.2", CrateDashLane.ResolveVersion(new ReleaseOptions(), "0.1.0", Tag));
        Assert.AreEqual("0.1.0-rc.3", CrateDashLane.ResolveVersion(new ReleaseOptions { Tag = "v0.1.0-rc.3" }, "0.1.0", Tag));
        Assert.AreEqual("0.1.0-rc.9", CrateDashLane.ResolveVersion(new ReleaseOptions { Version = "0.1.0-rc.9", Tag = "v0.1.0-rc.3" }, "0.1.0", Tag));
    }

    [TestMethod]
    public void The_free_ports_are_real_and_differ_by_protocol_use()
    {
        Assert.IsGreaterThan(0, CrateDashLane.FreePort(udp: true));
        Assert.IsGreaterThan(0, CrateDashLane.FreePort(udp: false));
    }
}
