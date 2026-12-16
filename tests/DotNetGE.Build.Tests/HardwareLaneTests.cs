using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>
/// The Hardware Lane (ADR 0027): the Backend result tests and the image tests on a real GPU. A lane that quietly ran on a software adapter would
/// let a release through on no hardware evidence, so the checks here are about refusing exactly that.
/// </summary>
[TestClass]
public sealed class HardwareLaneTests
{
    private const string RhiRun = """
        Vulkan adapter: NVIDIA GeForce RTX 2060 SUPER (Discrete).
        {"event":"run-start","registered":2}
        {"event":"case","name":"A","capabilities":[],"outcome":"passed","durationMs":1.000}
        {"event":"case","name":"B","capabilities":["gpu"],"outcome":"skipped","durationMs":0.000}
        {"event":"run-end","total":2,"passed":1,"failed":0,"skipped":1,"ok":true}
        """;

    private const string ImageRun = "Image adapter: NVIDIA GeForce RTX 2060 SUPER (Discrete).\n";

    [TestMethod]
    public void The_hardware_suites_are_the_ones_eng_case_counts_marks_and_include_Vulkan_results_and_images()
    {
        var names = HardwareLane.Suites(RepoPaths.Root).Select(s => s.Name).ToArray();

        CollectionAssert.IsSubsetOf(new[] { "Rhi.Vulkan", "Images.Vulkan" }, names);
        Assert.DoesNotContain("Core", names);
        Assert.IsTrue(HardwareLane.Suites(RepoPaths.Root).All(s => s.Hardware));
    }

    [TestMethod]
    public void The_lane_demands_a_hardware_adapter_from_every_host_and_never_a_skip()
    {
        var environment = HardwareLane.Environment;

        Assert.AreEqual("1", environment["DOTNETGE_REQUIRE_VULKAN"]);
        Assert.AreEqual("hardware", environment["DOTNETGE_VULKAN_ADAPTER"]);
        Assert.AreEqual("hardware", environment["DOTNETGE_IMAGE_ADAPTER"]);
        Assert.AreEqual("hardware", environment["DOTNETGE_D3D12_ADAPTER"]);
    }

    [TestMethod]
    public void The_adapter_a_host_names_is_read_from_its_output()
    {
        var lines = HardwareLane.AdapterLines(RhiRun);

        Assert.HasCount(1, lines);
        Assert.AreEqual("NVIDIA GeForce RTX 2060 SUPER", lines[0].Name);
        Assert.AreEqual("Discrete", lines[0].Kind);
    }

    [TestMethod]
    public void Runs_on_discrete_or_integrated_adapters_pass_the_adapter_check()
    {
        var runs = new Dictionary<string, string> { ["Rhi.Vulkan"] = RhiRun, ["Images.Vulkan"] = ImageRun.Replace("Discrete", "Integrated") };

        Assert.IsEmpty(HardwareLane.CheckAdapters(runs));
    }

    [TestMethod]
    public void A_run_on_a_software_adapter_fails_the_lane()
    {
        var runs = new Dictionary<string, string> { ["Rhi.Vulkan"] = RhiRun, ["Images.Vulkan"] = "Image adapter: llvmpipe (LLVM 19.1.0, 256 bits) (Software).\n" };

        var failure = HardwareLane.CheckAdapters(runs).Single();

        Assert.AreEqual("DNGE0420", failure.Id);
        StringAssert.Contains(failure.Message, "Images.Vulkan");
        StringAssert.Contains(failure.Message, "llvmpipe");
    }

    [TestMethod]
    public void A_Vulkan_suite_that_names_no_adapter_fails_the_lane()
    {
        var runs = new Dictionary<string, string> { ["Rhi.Vulkan"] = RhiRun, ["Images.Vulkan"] = "No Vulkan 1.3 adapter found: every image Case is skipped.\n" };

        var failure = HardwareLane.CheckAdapters(runs).Single();

        Assert.AreEqual("DNGE0420", failure.Id);
        StringAssert.Contains(failure.Message, "Images.Vulkan");
    }

    [TestMethod]
    public void The_summary_records_the_commit_the_adapters_and_the_Case_counts_for_the_release()
    {
        var runs = new Dictionary<string, string> { ["Rhi.Vulkan"] = RhiRun, ["Images.Vulkan"] = ImageRun };

        using var doc = JsonDocument.Parse(HardwareLane.Summary("abc123", runs));

        Assert.AreEqual("abc123", doc.RootElement.GetProperty("commit").GetString());
        var suites = doc.RootElement.GetProperty("suites").EnumerateArray().ToDictionary(s => s.GetProperty("name").GetString()!);
        Assert.AreEqual(1, suites["Rhi.Vulkan"].GetProperty("passed").GetInt32());
        Assert.AreEqual(1, suites["Rhi.Vulkan"].GetProperty("skipped").GetInt32());
        Assert.AreEqual(0, suites["Rhi.Vulkan"].GetProperty("failed").GetInt32());
        Assert.AreEqual("NVIDIA GeForce RTX 2060 SUPER (Discrete)", suites["Rhi.Vulkan"].GetProperty("adapters")[0].GetString());
    }
}
