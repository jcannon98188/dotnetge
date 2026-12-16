using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.D3D12.Tests;

/// <summary>What the Backend says about itself: the policy that keeps Vulkan the Windows default, the shader format it consumes, the adapters it lists.</summary>
[TestClass]
public sealed class BackendFacts
{
    [TestMethod]
    public void Direct3D_12_is_not_the_Windows_default_until_the_DXIL_gates_pass()
    {
        // ADR 0009: it becomes the default only after the managed DXIL backend passes the DXC validator on Windows and Linux CI, matches dxc on the derived parts and runs
        // identically on hardware and WARP. Flipping this constant is the one change that does it, and it comes with the CI evidence, never before.
        Assert.IsFalse(IsWindowsDefault());
    }

    // Read through a method so the compiler does not fold the constant and the analyzer does not flag the assertion.
    private static bool IsWindowsDefault() => D3D12Policy.IsWindowsDefaultBackend;

    [TestMethod]
    public void The_Backend_consumes_DXIL_executes_work_and_reports_the_baseline_or_better()
    {
        using var backend = D3D12BackendSetup.CreateBackend();

        Assert.AreEqual(ShaderFormat.Dxil, backend.Capabilities.ShaderFormat);
        Assert.IsTrue(backend.Capabilities.ExecutesGpuWork);
        Assert.AreEqual(0, D3D12Limits.Shortfalls(Limits.Baseline, backend.Capabilities.Limits).Count);
    }

    [TestMethod]
    public void The_adapter_list_names_each_adapter_and_includes_the_software_adapter()
    {
        var adapters = new D3D12AdapterSource().EnumerateAdapters();
        if (adapters.Count == 0)
        {
            Assert.Inconclusive("No Direct3D 12 adapter on this machine.");
        }

        Assert.IsTrue(adapters.All(a => !string.IsNullOrWhiteSpace(a.Name)));
        Assert.IsTrue(adapters.Any(a => a.Kind == AdapterKind.Software), "WARP should be listed");
    }

    [TestMethod]
    public void A_library_that_does_not_exist_means_no_Direct3D_12()
    {
        var source = new D3D12AdapterSource("this-library-does-not-exist.dll");

        Assert.IsFalse(source.GraphicsApiAvailable);
        Assert.AreEqual(0, source.EnumerateAdapters().Count);
    }

    [TestMethod]
    public void An_adapter_that_does_not_exist_is_refused_by_name()
    {
        if (new D3D12AdapterSource().EnumerateAdapters().Count == 0)
        {
            Assert.Inconclusive("No Direct3D 12 adapter on this machine.");
        }

        var error = Assert.ThrowsExactly<System.InvalidOperationException>(() => new D3D12Backend(new D3D12BackendOptions { AdapterName = "No Such Adapter" }));

        StringAssert.Contains(error.Message, "No Such Adapter");
    }
}
