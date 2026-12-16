using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>The decisions of the browser lane that do not need a browser: when a missing prerequisite is a skip and when it fails the build (ADR 0020).</summary>
[TestClass]
public sealed class BrowserLaneTests
{
    [TestMethod]
    public void The_missing_wasm_tools_workload_is_recognised_from_the_publish_output()
    {
        Assert.IsTrue(BrowserLane.IsMissingWorkload("error NETSDK1147: To build this project, the following workloads must be installed: wasm-tools"));
        Assert.IsFalse(BrowserLane.IsMissingWorkload("error CS0103: The name 'x' does not exist in the current context"));
    }

    [TestMethod]
    public void A_CI_run_is_recognised_by_either_variable()
    {
        Assert.IsTrue(BrowserLane.InCi(Env(("CI", "true"))));
        Assert.IsTrue(BrowserLane.InCi(Env(("GITHUB_ACTIONS", "true"))));
        Assert.IsFalse(BrowserLane.InCi(Env()));
        Assert.IsFalse(BrowserLane.InCi(Env(("CI", ""))));
    }

    private static System.Func<string, string?> Env(params (string Name, string Value)[] values)
    {
        var map = new Dictionary<string, string>();
        foreach (var (name, value) in values)
        {
            map[name] = value;
        }

        return name => map.TryGetValue(name, out var value) ? value : null;
    }
}
