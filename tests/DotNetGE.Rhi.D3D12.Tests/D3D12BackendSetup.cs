using System;
using DotNetGE.Conformance.Rhi;
using DotNetGE.Rhi.D3D12;
using DotNetGE.Testing.Cases;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Rhi.D3D12.Tests;

/// <summary>
/// Points the generated Case adapter at the Direct3D 12 Backend and advertises the capability tags it earns. Where the machine has no Direct3D 12 adapter the Backend
/// advertises nothing, so every Case is skipped and the Backend tests are inconclusive, unless <c>DOTNETGE_REQUIRE_D3D12=1</c> (CI), which makes that a failure.
/// <c>DOTNETGE_D3D12_ADAPTER</c> picks the adapter; CI names WARP, "Microsoft Basic Render Driver".
/// </summary>
[TestClass]
public static class D3D12BackendSetup
{
    private static bool s_available;

    [AssemblyInitialize]
    public static void Initialize(TestContext context)
    {
        s_available = new D3D12AdapterSource().EnumerateAdapters().Count > 0;
        if (!s_available)
        {
            if (Environment.GetEnvironmentVariable("DOTNETGE_REQUIRE_D3D12") == "1")
            {
                throw new InvalidOperationException("DOTNETGE_REQUIRE_D3D12=1 but no Direct3D 12 adapter (feature level 11_0) was found.");
            }

            Environment.SetEnvironmentVariable(CaseAdapter.CapabilitiesVariable, string.Empty);
            return;
        }

        RhiConformance.Use(() => new D3D12Backend());
        using var probe = new D3D12Backend();
        Environment.SetEnvironmentVariable(CaseAdapter.CapabilitiesVariable, string.Join(';', RhiConformance.CapabilitiesFor(probe.Capabilities)));
    }

    /// <summary>A Direct3D 12 Backend, or an inconclusive test when the machine has no Direct3D 12 adapter.</summary>
    public static D3D12Backend CreateBackend(D3D12BackendOptions? options = null)
    {
        if (!s_available)
        {
            Assert.Inconclusive("No Direct3D 12 adapter on this machine.");
        }

        return new D3D12Backend(options);
    }
}
