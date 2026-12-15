using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DotNetGE.Conformance.Platform;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Platform.Desktop.Tests;

/// <summary>The desktop layer against the Platform Layer Conformance Suite (ADR 0020): every Case it advertises must pass, and none may be skipped.</summary>
[TestClass]
public sealed class DesktopConformanceTests
{
    [TestInitialize]
    public void Setup() => Sdl3Requirement.Require();

    [TestMethod]
    public void The_desktop_layer_passes_the_Platform_Layer_Conformance_Suite()
    {
        var output = new StringWriter();

        var exit = PlatformConformance.Run([], () => new DesktopHarness(), output);

        var cases = output.ToString()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => JsonDocument.Parse(line).RootElement)
            .Where(e => e.GetProperty("event").GetString() == "case")
            .Select(e => (Name: e.GetProperty("name").GetString()!, Outcome: e.GetProperty("outcome").GetString()!))
            .ToList();
        var failed = cases.Where(c => c.Outcome == "failed").Select(c => c.Name).ToList();
        var skipped = cases.Where(c => c.Outcome != "passed" && c.Outcome != "failed").Select(c => c.Name).ToList();
        Assert.AreEqual(0, failed.Count, "failed: " + string.Join(", ", failed) + Environment.NewLine + output);
        Assert.AreEqual(0, skipped.Count, "skipped: " + string.Join(", ", skipped));
        Assert.AreEqual(0, exit, output.ToString());
        Assert.IsTrue(cases.Count >= 10, "the suite ran its Cases: " + cases.Count);
    }
}
