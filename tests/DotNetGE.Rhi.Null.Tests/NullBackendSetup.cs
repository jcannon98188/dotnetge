using DotNetGE.Conformance.Rhi;
using DotNetGE.Rhi.Null;
using DotNetGE.Testing.Cases;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.Null.Tests;

/// <summary>Points the generated Case adapter at the null Backend and advertises the capability tags it earns.</summary>
[TestClass]
public static class NullBackendSetup
{
    [AssemblyInitialize]
    public static void Initialize(TestContext context)
    {
        RhiConformance.Use(() => new NullBackend());
        var tags = RhiConformance.CapabilitiesFor(new NullBackend().Capabilities);
        System.Environment.SetEnvironmentVariable(CaseAdapter.CapabilitiesVariable, string.Join(';', tags));
    }
}
