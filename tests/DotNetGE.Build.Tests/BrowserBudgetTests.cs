using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>The browser budgets of ADR 0027: the published bundle size and the linear memory a running Game may use (ADR 0006's 512 MB).</summary>
[TestClass]
public sealed class BrowserBudgetTests
{
    private const string Json = """{ "maxBundleBytes": 1000, "maxLinearMemoryBytes": 536870912, "reason": "test" }""";

    [TestMethod]
    public void A_measurement_at_or_under_both_budgets_passes()
    {
        var budget = BrowserBudget.Parse(Json);

        Assert.AreEqual(0, budget.Check(bundleBytes: 1000, linearMemoryBytes: 536870912).Count);
        Assert.AreEqual(0, budget.Check(bundleBytes: 1, linearMemoryBytes: 1).Count);
    }

    [TestMethod]
    public void A_bundle_over_its_budget_fails_the_build_and_names_both_numbers()
    {
        var budget = BrowserBudget.Parse(Json);

        var failure = budget.Check(bundleBytes: 1001, linearMemoryBytes: 1).Single();

        Assert.AreEqual("DNGE0410", failure.Id);
        StringAssert.Contains(failure.Message, "1001");
        StringAssert.Contains(failure.Message, "1000");
    }

    [TestMethod]
    public void Linear_memory_over_the_budget_fails_the_build_and_names_both_numbers()
    {
        var budget = BrowserBudget.Parse(Json);

        var failure = budget.Check(bundleBytes: 1, linearMemoryBytes: 536870913).Single();

        Assert.AreEqual("DNGE0411", failure.Id);
        StringAssert.Contains(failure.Message, "536870913");
        StringAssert.Contains(failure.Message, "536870912");
    }

    [TestMethod]
    public void Both_budgets_can_fail_at_once()
    {
        var budget = BrowserBudget.Parse(Json);

        Assert.AreEqual(2, budget.Check(bundleBytes: 2000, linearMemoryBytes: 1L << 30).Count);
    }

    [TestMethod]
    public void A_budget_with_a_missing_or_nonpositive_number_is_rejected()
    {
        Assert.ThrowsExactly<FormatException>(() => BrowserBudget.Parse("""{ "maxBundleBytes": 1000 }"""));
        Assert.ThrowsExactly<FormatException>(() => BrowserBudget.Parse("""{ "maxBundleBytes": 0, "maxLinearMemoryBytes": 5 }"""));
        Assert.ThrowsExactly<FormatException>(() => BrowserBudget.Parse("not json"));
    }

    [TestMethod]
    public void The_budget_file_of_this_repo_holds_ADR_0006s_512_MiB_linear_memory_ceiling()
    {
        var budget = BrowserBudget.Load(RepoPaths.Root);

        Assert.AreEqual(512L * 1024 * 1024, budget.MaxLinearMemoryBytes);
        Assert.IsTrue(budget.MaxBundleBytes > 0);
    }

    [TestMethod]
    public void The_Canvas_Launcher_has_its_own_bundle_ceiling_and_falls_back_to_the_shared_one()
    {
        var shared = BrowserBudget.Parse(Json);
        Assert.AreEqual(1000, shared.ForCanvas().MaxBundleBytes);

        var own = BrowserBudget.Parse("""{ "maxBundleBytes": 1000, "maxCanvasBundleBytes": 5000, "maxLinearMemoryBytes": 536870912 }""");
        Assert.AreEqual(1000, own.MaxBundleBytes);
        Assert.AreEqual(5000, own.ForCanvas().MaxBundleBytes);
        Assert.AreEqual(0, own.ForCanvas().Check(bundleBytes: 5000, linearMemoryBytes: 1).Count);
        Assert.AreEqual("DNGE0410", own.ForCanvas().Check(bundleBytes: 5001, linearMemoryBytes: 1).Single().Id);
        Assert.ThrowsExactly<FormatException>(() => BrowserBudget.Parse("""{ "maxBundleBytes": 1000, "maxCanvasBundleBytes": 0, "maxLinearMemoryBytes": 5 }"""));
    }

    [TestMethod]
    public void The_memory_alone_can_be_checked_for_a_placement_whose_bundle_is_the_same_files()
    {
        var budget = BrowserBudget.Parse(Json);

        Assert.AreEqual(0, budget.CheckMemory(budget.MaxLinearMemoryBytes).Count);
        Assert.AreEqual("DNGE0411", budget.CheckMemory(budget.MaxLinearMemoryBytes + 1).Single().Id);
        Assert.AreEqual("DNGE0411", budget.Check(bundleBytes: 1, budget.MaxLinearMemoryBytes + 1).Single().Id);
    }

    [TestMethod]
    public void The_size_of_a_bundle_counts_each_file_once_and_skips_the_precompressed_copies()
    {
        using var repo = new FakeRepo();
        repo.Write("w/_framework/a.wasm", new string('a', 100));
        repo.Write("w/_framework/a.wasm.br", new string('b', 10));
        repo.Write("w/_framework/a.wasm.gz", new string('c', 20));
        repo.Write("w/index.html", new string('d', 5));

        Assert.AreEqual(105, BrowserBudget.BundleSize(System.IO.Path.Combine(repo.Root, "w")));
    }
}
