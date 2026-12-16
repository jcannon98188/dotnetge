using System;
using DotNetGE.Conformance.Rhi;
using DotNetGE.Rhi.Vulkan;
using DotNetGE.Testing.Cases;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Rhi.Vulkan.Tests;

/// <summary>
/// Points the generated Case adapter at the Vulkan Backend and advertises the capability tags it earns. Where the machine has no Vulkan 1.3 adapter the Backend
/// advertises nothing, so every Case is skipped and the Backend tests are inconclusive, unless <c>DOTNETGE_REQUIRE_VULKAN=1</c> (CI), which makes that a failure.
/// </summary>
[TestClass]
public static class VulkanBackendSetup
{
    private static bool s_available;

    [AssemblyInitialize]
    public static void Initialize(TestContext context)
    {
        s_available = new VulkanAdapterSource().EnumerateAdapters().Count > 0;
        if (!s_available)
        {
            if (Environment.GetEnvironmentVariable("DOTNETGE_REQUIRE_VULKAN") == "1")
            {
                throw new InvalidOperationException("DOTNETGE_REQUIRE_VULKAN=1 but no Vulkan 1.3 adapter was found.");
            }

            Environment.SetEnvironmentVariable(CaseAdapter.CapabilitiesVariable, string.Empty);
            return;
        }

        RhiConformance.Use(() => new VulkanBackend());
        using var probe = new VulkanBackend();
        Environment.SetEnvironmentVariable(CaseAdapter.CapabilitiesVariable, string.Join(';', RhiConformance.CapabilitiesFor(probe.Capabilities)));
    }

    /// <summary>A Vulkan Backend, or an inconclusive test when the machine has no Vulkan adapter.</summary>
    public static VulkanBackend CreateBackend(VulkanBackendOptions? options = null)
    {
        if (!s_available)
        {
            Assert.Inconclusive("No Vulkan 1.3 adapter on this machine.");
        }

        return new VulkanBackend(options);
    }
}
