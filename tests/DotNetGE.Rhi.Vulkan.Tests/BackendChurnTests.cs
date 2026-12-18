using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.Vulkan.Tests;

/// <summary>
/// A process that makes and drops many Backends, as this test run does, must not take the NVIDIA driver through the loop that crashed it natively under load: each drop destroyed the
/// process's last <c>VkInstance</c> (showcase-demos/20, ADR 0044). The driver's fault cannot be provoked on demand, so the first test holds the cause (a resident instance outlives every
/// Backend) and the second runs the loop that crashed.
/// </summary>
[TestClass]
public sealed class BackendChurnTests
{
    [TestMethod]
    public void A_resident_instance_outlives_every_Backend()
    {
        var backend = VulkanBackendSetup.CreateBackend();
        Assert.IsTrue(VulkanInstance.DriverResident, "making a Backend leaves the process's resident instance up");
        backend.Dispose();

        Assert.IsTrue(VulkanInstance.DriverResident, "the resident instance stays after the Backend is dropped");
    }

    [TestMethod]
    public void Many_Backends_can_be_made_and_dropped_in_one_process()
    {
        for (var i = 0; i < 40; i++)
        {
            VulkanBackendSetup.CreateBackend().Dispose();
        }
    }
}
