using System;
using System.Linq;
using PlatformLayerStub;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Conformance.Platform.Tests;

/// <summary>The suite against an out-of-tree style layer: a correct callback-driven layer passes, and each deliberate bug is caught by the Case named for it.</summary>
[TestClass]
public sealed class StubLayerTests
{
    [TestMethod]
    public void A_correct_callback_driven_layer_whose_Run_returns_early_passes_every_Case()
    {
        var result = DefectCheck.RunSuite(StubDefects.None);

        Assert.AreEqual(0, result.ExitCode, string.Join(", ", result.Failed));
        Assert.AreEqual(0, result.Failed.Count);
        Assert.AreEqual(0, result.Skipped.Count, "the stub can fail storage writes, so it earns every capability tag");
        Assert.AreEqual(16, result.Passed.Count);
    }

    [TestMethod]
    public void Every_defect_is_listed_so_none_escapes_the_check()
    {
        var defects = Enum.GetValues<StubDefects>().Where(d => d != StubDefects.None).ToArray();

        CollectionAssert.AreEquivalent(defects, DefectCheck.MustFail.Keys.ToArray());
    }

    [TestMethod]
    [DynamicData(nameof(Defects))]
    public void A_layer_with_a_deliberate_bug_fails_the_Case_named_for_it(StubDefects defect, string method)
    {
        var result = DefectCheck.RunSuite(defect);

        Assert.AreNotEqual(0, result.ExitCode, defect.ToString());
        Assert.IsTrue(DefectCheck.Contains(result.Failed, method), $"{defect} should fail {method}; failed: {string.Join(", ", result.Failed)}");
    }

    [TestMethod]
    public void A_layer_that_cannot_fail_a_write_skips_the_fault_Case_rather_than_failing_it()
    {
        var result = DefectCheck.RunSuite(() => new NoFaultHarness());

        Assert.AreEqual(0, result.ExitCode, string.Join(", ", result.Failed));
        Assert.AreEqual(1, result.Skipped.Count);
        Assert.IsTrue(DefectCheck.Contains(result.Skipped, "A_failed_write_reports_Failed_and_leaves_the_previous_blob_whole"));
        Assert.AreEqual(15, result.Passed.Count);
    }

    public static System.Collections.Generic.IEnumerable<object[]> Defects =>
        DefectCheck.MustFail.Select(p => new object[] { p.Key, p.Value });

    private sealed class NoFaultHarness : IPlatformLayerHarness
    {
        private readonly StubHarness _inner = new();

        public DotNetGE.Hosting.IPlatformLayer Layer => _inner.Layer;

        public bool CanFailStorageWrites => false;

        public int Pump(int frames) => _inner.Pump(frames);

        public void Suspend() => _inner.Suspend();

        public void Resume() => _inner.Resume();

        public void SetSurface(int width, int height) => _inner.SetSurface(width, height);

        public byte[]? ReadStored(DotNetGE.Hosting.StorageArea area, string name) => _inner.ReadStored(area, name);

        public void FailNextStorageWrite() => throw new NotSupportedException();

        public void Dispose() => _inner.Dispose();
    }
}
