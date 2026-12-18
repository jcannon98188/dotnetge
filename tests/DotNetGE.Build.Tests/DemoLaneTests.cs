using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>The skeleton the demo lanes share (Crate Dash, the 3D and the 2D stress demo): a missing SDL3 library is a loud skip on a developer machine and a failure in CI (ADR 0020).</summary>
[TestClass]
public sealed class DemoLaneTests
{
    [TestMethod]
    public void A_missing_SDL3_library_fails_the_lane_in_CI()
    {
        var directory = EmptyDirectory();
        var output = new StringWriter();
        var failures = new List<string>();

        var canRun = DemoLane.SdlPresent(inCi: true, "win-x64", directory, 441, output, failures);

        Assert.IsFalse(canRun);
        Assert.AreEqual(1, failures.Count, output.ToString());
        StringAssert.Contains(failures[0], "error DNGE0441");
        StringAssert.Contains(failures[0], "failure, not a skip");
    }

    [TestMethod]
    public void A_missing_SDL3_library_is_a_loud_skip_outside_CI_and_not_a_failure()
    {
        var directory = EmptyDirectory();
        var output = new StringWriter();
        var failures = new List<string>();

        var canRun = DemoLane.SdlPresent(inCi: false, "win-x64", directory, 441, output, failures);

        Assert.IsFalse(canRun);
        Assert.AreEqual(0, failures.Count);
        StringAssert.Contains(output.ToString(), "SKIPPED");
        StringAssert.Contains(output.ToString(), "NOT run");
        StringAssert.Contains(output.ToString(), "not a pass");
    }

    [TestMethod]
    public void A_host_with_no_SDL3_library_at_all_fails_in_CI_as_well()
    {
        var failures = new List<string>();

        var canRun = DemoLane.SdlPresent(inCi: true, "linux-arm64", EmptyDirectory(), 446, new StringWriter(), failures);

        Assert.IsFalse(canRun);
        Assert.AreEqual(1, failures.Count);
        StringAssert.Contains(failures[0], "DNGE0446");
    }

    [TestMethod]
    public void A_library_next_to_the_Launcher_lets_it_run_in_CI_and_outside()
    {
        var directory = EmptyDirectory();
        File.WriteAllText(Path.Combine(directory, "SDL3.dll"), "x");

        foreach (var inCi in new[] { true, false })
        {
            var failures = new List<string>();

            Assert.IsTrue(DemoLane.SdlPresent(inCi, "win-x64", directory, 441, new StringWriter(), failures));
            Assert.AreEqual(0, failures.Count);
        }
    }

    private static string EmptyDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "dngeBuildTests", Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        return directory;
    }
}
