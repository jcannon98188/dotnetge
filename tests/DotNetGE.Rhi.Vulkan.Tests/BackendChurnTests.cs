using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.Vulkan.Tests;

/// <summary>
/// A process that makes and drops many Backends, as this test run does, must not take the NVIDIA driver through the loop that crashed it natively under load: each drop destroyed the
/// process's last <c>VkInstance</c> (showcase-demos/20, ADR 0046). The driver's fault cannot be provoked on demand, so neither test fails deterministically without the workaround: the first
/// pins the mechanism of the workaround (a resident instance outlives every Backend), and it asserts a state that the workaround itself creates, so it proves the workaround is in place and not that
/// it works. The second runs the loop that crashed; on an idle machine it passes with or without the workaround, and only under the load that crashed it (ADR 0046 records the A/B) does it tell the two apart.
/// </summary>
[TestClass]
public sealed class BackendChurnTests
{
    [TestMethod]
    public void The_workaround_is_in_place_a_resident_instance_outlives_every_Backend()
    {
        var backend = VulkanBackendSetup.CreateBackend();
        Assert.IsTrue(VulkanInstance.DriverResident, "making a Backend leaves the process's resident instance up");
        backend.Dispose();

        Assert.IsTrue(VulkanInstance.DriverResident, "the resident instance stays after the Backend is dropped");
    }

    [TestMethod]
    public void Many_Backends_can_be_made_and_dropped_in_one_process_the_loop_that_crashed_under_load()
    {
        for (var i = 0; i < 40; i++)
        {
            VulkanBackendSetup.CreateBackend().Dispose();
        }
    }
}
