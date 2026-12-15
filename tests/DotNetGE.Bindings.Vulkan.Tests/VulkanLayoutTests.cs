using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Bindings.Vulkan.Tests;

/// <summary>The generated C# structs have the size and field offsets the registry gives, so a struct the driver fills in is read where it was written.</summary>
[TestClass]
public sealed class VulkanLayoutTests
{
    [TestMethod]
    public void Every_bound_struct_has_the_C_size_and_field_offsets()
    {
        var failures = VulkanLayout.Verify();

        Assert.AreEqual(0, failures.Count, string.Join(Environment.NewLine, failures));
    }

    [TestMethod]
    public void The_structures_the_Backend_fills_in_have_the_sizes_the_specification_gives()
    {
        unsafe
        {
            Assert.AreEqual(8, sizeof(VkBuffer));
            Assert.AreEqual(8, sizeof(VkInstance));
            Assert.AreEqual(504, sizeof(VkPhysicalDeviceLimits));
            Assert.AreEqual(824, sizeof(VkPhysicalDeviceProperties));
            Assert.AreEqual(520, sizeof(VkPhysicalDeviceMemoryProperties));
            Assert.AreEqual(8, sizeof(VkExtent2D));
        }
    }

    [TestMethod]
    public void Functions_are_not_callable_before_the_loader_is_loaded_and_say_so()
    {
        Assert.IsFalse(Vk.IsLoaded);
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => Vk.vkDeviceWaitIdle(default));

        StringAssert.Contains(error.Message, "vkDeviceWaitIdle");
    }

    [TestMethod]
    public void LoadGlobal_names_the_first_function_the_loader_lacks()
    {
        var error = Assert.ThrowsExactly<EntryPointNotFoundException>(() => Vk.LoadGlobal(_ => 0));

        StringAssert.Contains(error.Message, "vkGetInstanceProcAddr");
        Assert.IsFalse(Vk.IsGlobalLoaded);
    }

    [TestMethod]
    public void Load_names_the_first_core_function_the_lookup_lacks()
    {
        var error = Assert.ThrowsExactly<EntryPointNotFoundException>(() => Vk.Load(_ => 0));

        StringAssert.Contains(error.Message, "vk");
        Assert.IsFalse(Vk.IsLoaded);
    }
}
