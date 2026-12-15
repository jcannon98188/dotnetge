using System;
using System.IO;
using DotNetGE.Tools.Bindgen;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Bindings.Vulkan.Tests;

/// <summary>
/// The Vulkan generator and its drift gate (ADR 0007): a tiny registry in, the bound types, constants and functions out; regenerating with no
/// input change writes no diff; a hand edit, a changed registry or a missing file fails the check.
/// </summary>
[TestClass]
public sealed class BindgenVulkanTests
{
    private const string Config = """
        {
          // a tiny config for the command-line tests
          "version": "Vulkan 0.0.1",
          "features": ["VK_VERSION_1_0"],
          "extensions": ["VK_KHR_swapchain"],
          "commands": ["vkGetInstanceProcAddr", "vkCreateInstance", "vkCreateBuffer", "vkDestroyBuffer", "vkCreateSwapchainKHR"],
          "types": ["VkPhysicalDeviceProperties"],
          "constants": ["VK_MAX_*", "VK_WHOLE_SIZE", "VK_KHR_SWAPCHAIN_*"],
          "typeOverrides": { "HWND": "nint" },
        }
        """;

    private const string Registry = """
        <?xml version="1.0" encoding="UTF-8"?>
        <registry>
          <platforms><platform name="win32" protect="VK_USE_PLATFORM_WIN32_KHR"/></platforms>
          <types>
            <type category="define">#define <name>VK_MAKE_VERSION</name>(major, minor, patch) 0</type>
            <type requires="windows" name="HWND"/>
            <type category="basetype">typedef <type>uint32_t</type> <name>VkBool32</name>;</type>
            <type category="basetype">typedef <type>uint64_t</type> <name>VkDeviceSize</name>;</type>
            <type category="basetype">typedef <type>uint32_t</type> <name>VkFlags</name>;</type>
            <type requires="VkBufferUsageFlagBits" category="bitmask">typedef <type>VkFlags</type> <name>VkBufferUsageFlags</name>;</type>
            <type category="handle" objtypeenum="VK_OBJECT_TYPE_INSTANCE"><type>VK_DEFINE_HANDLE</type>(<name>VkInstance</name>)</type>
            <type category="handle" objtypeenum="VK_OBJECT_TYPE_DEVICE"><type>VK_DEFINE_HANDLE</type>(<name>VkDevice</name>)</type>
            <type category="handle" objtypeenum="VK_OBJECT_TYPE_BUFFER"><type>VK_DEFINE_NON_DISPATCHABLE_HANDLE</type>(<name>VkBuffer</name>)</type>
            <type category="handle" objtypeenum="VK_OBJECT_TYPE_SWAPCHAIN_KHR"><type>VK_DEFINE_NON_DISPATCHABLE_HANDLE</type>(<name>VkSwapchainKHR</name>)</type>
            <type category="funcpointer"><proto><type>void</type> <name>PFN_vkVoidFunction</name></proto></type>
            <type category="enum" name="VkResult"/>
            <type category="enum" name="VkStructureType"/>
            <type category="enum" name="VkBufferUsageFlagBits"/>
            <type category="struct" name="VkAllocationCallbacks">
              <member><type>void</type>* <name>pUserData</name></member>
            </type>
            <type category="struct" name="VkBufferCreateInfo">
              <member values="VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO"><type>VkStructureType</type> <name>sType</name></member>
              <member>const <type>void</type>* <name>pNext</name></member>
              <member><type>VkDeviceSize</type> <name>size</name></member>
              <member optional="true"><type>VkBufferUsageFlags</type> <name>usage</name></member>
              <member optional="true">const <type>uint32_t</type>* <name>pQueueFamilyIndices</name></member>
            </type>
            <type category="struct" name="VkMemoryType">
              <member><type>uint32_t</type> <name>propertyFlags</name></member>
              <member><type>uint32_t</type> <name>heapIndex</name></member>
            </type>
            <type category="struct" name="VkPhysicalDeviceProperties">
              <member><type>uint32_t</type> <name>apiVersion</name></member>
              <member><type>char</type> <name>deviceName</name>[<enum>VK_MAX_NAME</enum>]</member>
              <member><type>VkMemoryType</type> <name>types</name>[<enum>VK_MAX_TYPES</enum>]</member>
              <member><type>float</type> <name>limit</name></member>
            </type>
            <type category="struct" name="VkSwapchainCreateInfoKHR">
              <member values="VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR"><type>VkStructureType</type> <name>sType</name></member>
              <member><type>VkSwapchainKHR</type> <name>oldSwapchain</name></member>
            </type>
            <type category="struct" name="VkSci" api="vulkansc"><member><type>uint32_t</type> <name>sc</name></member></type>
          </types>
          <enums name="API Constants" comment="Vulkan hardcoded constants">
            <enum value="256" name="VK_MAX_NAME"/>
            <enum value="2" name="VK_MAX_TYPES"/>
            <enum value="(~0ULL)" type="uint64_t" name="VK_WHOLE_SIZE"/>
            <enum value="(~0U)" name="VK_ATTACHMENT_UNUSED"/>
          </enums>
          <enums name="VkResult" type="enum">
            <enum value="0" name="VK_SUCCESS"/>
            <enum value="-1" name="VK_ERROR_OUT_OF_HOST_MEMORY"/>
          </enums>
          <enums name="VkStructureType" type="enum">
            <enum value="12" name="VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO"/>
          </enums>
          <enums name="VkBufferUsageFlagBits" type="bitmask">
            <enum bitpos="0" name="VK_BUFFER_USAGE_TRANSFER_SRC_BIT"/>
            <enum bitpos="4" name="VK_BUFFER_USAGE_UNIFORM_BUFFER_BIT"/>
          </enums>
          <commands>
            <command>
              <proto><type>PFN_vkVoidFunction</type> <name>vkGetInstanceProcAddr</name></proto>
              <param optional="true"><type>VkInstance</type> <name>instance</name></param>
              <param>const <type>char</type>* <name>pName</name></param>
            </command>
            <command successcodes="VK_SUCCESS">
              <proto><type>VkResult</type> <name>vkCreateInstance</name></proto>
              <param><type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
              <param><type>VkInstance</type>* <name>pInstance</name></param>
            </command>
            <command successcodes="VK_SUCCESS">
              <proto><type>VkResult</type> <name>vkCreateBuffer</name></proto>
              <param><type>VkDevice</type> <name>device</name></param>
              <param>const <type>VkBufferCreateInfo</type>* <name>pCreateInfo</name></param>
              <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
              <param><type>VkBuffer</type>* <name>pBuffer</name></param>
            </command>
            <command>
              <proto><type>void</type> <name>vkDestroyBuffer</name></proto>
              <param><type>VkDevice</type> <name>device</name></param>
              <param optional="true"><type>VkBuffer</type> <name>buffer</name></param>
              <param optional="true">const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
            </command>
            <command successcodes="VK_SUCCESS">
              <proto><type>VkResult</type> <name>vkCreateSwapchainKHR</name></proto>
              <param><type>VkDevice</type> <name>device</name></param>
              <param>const <type>VkSwapchainCreateInfoKHR</type>* <name>pCreateInfo</name></param>
              <param>const <type>VkAllocationCallbacks</type>* <name>pAllocator</name></param>
              <param><type>VkSwapchainKHR</type>* <name>pSwapchain</name></param>
            </command>
            <command successcodes="VK_SUCCESS" api="vulkansc">
              <proto><type>VkResult</type> <name>vkScOnly</name></proto>
            </command>
          </commands>
          <feature api="vulkan,vulkansc" name="VK_VERSION_1_0" number="1.0">
            <require>
              <type name="VkBufferCreateInfo"/>
              <command name="vkGetInstanceProcAddr"/>
              <command name="vkCreateInstance"/>
              <command name="vkCreateBuffer"/>
              <command name="vkDestroyBuffer"/>
              <enum extends="VkResult" name="VK_ERROR_DEVICE_LOST" value="-4"/>
            </require>
          </feature>
          <extensions>
            <extension name="VK_KHR_swapchain" number="2" type="device" supported="vulkan">
              <require>
                <enum value="70" name="VK_KHR_SWAPCHAIN_SPEC_VERSION"/>
                <enum value="&quot;VK_KHR_swapchain&quot;" name="VK_KHR_SWAPCHAIN_EXTENSION_NAME"/>
                <enum offset="0" extends="VkStructureType" name="VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR"/>
                <enum offset="1" extends="VkResult" dir="-" name="VK_ERROR_OUT_OF_DATE_KHR"/>
                <enum bitpos="5" extends="VkBufferUsageFlagBits" name="VK_BUFFER_USAGE_FAKE_BIT_KHR"/>
                <enum extends="VkBufferUsageFlagBits" name="VK_BUFFER_USAGE_FAKE_ALIAS_KHR" alias="VK_BUFFER_USAGE_FAKE_BIT_KHR"/>
                <command name="vkCreateSwapchainKHR"/>
              </require>
            </extension>
            <extension name="VK_SC_only" number="3" type="device" supported="vulkansc">
              <require><command name="vkScOnly"/></require>
            </extension>
          </extensions>
        </registry>
        """;

    private static string MakeRepo(string? registry = null, string? config = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "dotnetge-bindgen-vk-" + Guid.NewGuid().ToString("N"));
        var tool = Path.Combine(root, "tools", "Tools.Bindgen");
        Directory.CreateDirectory(Path.Combine(tool, "headers", "vulkan"));
        File.WriteAllText(Path.Combine(tool, "vulkan.bindgen.json"), config ?? Config);
        File.WriteAllText(Path.Combine(tool, "headers", "vulkan", "vk.xml"), registry ?? Registry);
        File.WriteAllText(Path.Combine(root, "DotNetGE.slnx"), "<Solution />");
        return root;
    }

    private static (int Code, string Output) Run(params string[] args)
    {
        var output = new StringWriter();
        var code = Cli.Run(args, output);
        return (code, output.ToString());
    }

    private static string Generated(string root, string name) => Path.Combine(root, "src", "Bindings.Vulkan", "Generated", name);

    private static string Read(string root, string name) => File.ReadAllText(Generated(root, name));

    private static string Generate(out string root, string? registry = null, string? config = null)
    {
        root = MakeRepo(registry, config);
        var (code, output) = Run("vulkan", "--repo", root);
        Assert.AreEqual(0, code, output);
        return root;
    }

    [TestMethod]
    public void Generating_writes_the_binding_files_and_the_layout_table()
    {
        var root = Generate(out _);
        try
        {
            Assert.IsTrue(File.Exists(Generated(root, "Vulkan.Types.g.cs")));
            Assert.IsTrue(File.Exists(Generated(root, "Vulkan.Constants.g.cs")));
            Assert.IsTrue(File.Exists(Generated(root, "Vulkan.Functions.g.cs")));
            Assert.IsTrue(File.Exists(Path.Combine(root, "tests", "DotNetGE.Bindings.Vulkan.Tests", "Generated", "VulkanLayout.g.cs")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void Handles_are_typed_wrappers_and_dispatchable_ones_are_pointer_sized()
    {
        var root = Generate(out _);
        try
        {
            var types = Read(root, "Vulkan.Types.g.cs");
            StringAssert.Contains(types, "public struct VkInstance\n{\n    public nint Handle;\n}");
            StringAssert.Contains(types, "public struct VkBuffer\n{\n    public ulong Handle;\n}");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void Enums_gather_the_values_features_and_extensions_add_with_their_registry_numbering()
    {
        var root = Generate(out _);
        try
        {
            var types = Read(root, "Vulkan.Types.g.cs");
            StringAssert.Contains(types, "public enum VkResult : int");
            StringAssert.Contains(types, "VK_ERROR_DEVICE_LOST = -4,");
            StringAssert.Contains(types, "VK_ERROR_OUT_OF_DATE_KHR = -1000001001,");
            StringAssert.Contains(types, "VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR = 1000001000,");
            StringAssert.Contains(types, "[Flags]\npublic enum VkBufferUsageFlagBits : uint");
            StringAssert.Contains(types, "VK_BUFFER_USAGE_UNIFORM_BUFFER_BIT = 16,");
            StringAssert.Contains(types, "VK_BUFFER_USAGE_FAKE_ALIAS_KHR = 32,");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void Structs_use_the_bits_enum_for_flags_and_fixed_buffers_for_character_arrays()
    {
        var root = Generate(out _);
        try
        {
            var types = Read(root, "Vulkan.Types.g.cs");
            StringAssert.Contains(types, "public VkBufferUsageFlagBits usage;");
            StringAssert.Contains(types, "public ulong size;");
            StringAssert.Contains(types, "public VkStructureType sType;");
            StringAssert.Contains(types, "public void* pNext;");
            StringAssert.Contains(types, "public fixed byte deviceName[256];");
            StringAssert.Contains(types, "public VkMemoryType_Array2 types;");
            StringAssert.Contains(types, "[InlineArray(2)]");
            Assert.IsFalse(types.Contains("VkSci", StringComparison.Ordinal), "Vulkan SC entries are not bound");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void Constants_bind_numbers_all_ones_values_and_extension_names()
    {
        var root = Generate(out _);
        try
        {
            var constants = Read(root, "Vulkan.Constants.g.cs");
            StringAssert.Contains(constants, "public const uint VK_MAX_NAME = 256;");
            StringAssert.Contains(constants, "public const ulong VK_WHOLE_SIZE = ~0ul;");
            StringAssert.Contains(constants, "public const uint VK_KHR_SWAPCHAIN_SPEC_VERSION = 70;");
            StringAssert.Contains(constants, "public static ReadOnlySpan<byte> VK_KHR_SWAPCHAIN_EXTENSION_NAME => \"VK_KHR_swapchain\"u8;");
            Assert.IsFalse(constants.Contains("VK_ATTACHMENT_UNUSED", StringComparison.Ordinal), "only the constants the config names are bound");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void Functions_are_function_pointers_and_the_override_types_are_used_where_the_registry_leaves_them_open()
    {
        var root = Generate(out _);
        try
        {
            var functions = Read(root, "Vulkan.Functions.g.cs");
            StringAssert.Contains(functions, "private static delegate* unmanaged[Cdecl]<VkDevice, VkBuffer, VkAllocationCallbacks*, void> s_vkDestroyBuffer;");
            StringAssert.Contains(functions, "public static VkResult vkCreateBuffer(VkDevice device, VkBufferCreateInfo* pCreateInfo, VkAllocationCallbacks* pAllocator, VkBuffer* pBuffer)");
            StringAssert.Contains(functions, "public static void LoadGlobal(Func<string, nint> getExport)");
            StringAssert.Contains(functions, "public static void Load(VkInstance instance)");
            Assert.IsFalse(functions.Contains("vkScOnly", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void Regenerating_with_no_input_change_leaves_every_file_byte_for_byte_alone_and_the_check_passes()
    {
        var root = Generate(out _);
        try
        {
            var path = Generated(root, "Vulkan.Types.g.cs");
            var before = File.ReadAllBytes(path);
            var stamp = File.GetLastWriteTimeUtc(path);

            var (regenerate, _) = Run("vulkan", "--repo", root);
            var (check, output) = Run("vulkan", "--check", "--repo", root);

            Assert.AreEqual(0, regenerate);
            Assert.AreEqual(0, check, output);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
            Assert.AreEqual(stamp, File.GetLastWriteTimeUtc(path), "an unchanged file is not rewritten");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void The_check_fails_naming_the_file_when_a_committed_binding_was_edited_by_hand()
    {
        var root = Generate(out _);
        try
        {
            File.AppendAllText(Generated(root, "Vulkan.Constants.g.cs"), "// a hand edit\n");

            var (code, output) = Run("vulkan", "--check", "--repo", root);

            Assert.AreEqual(1, code);
            StringAssert.Contains(output, "Vulkan.Constants.g.cs");
            StringAssert.Contains(output, "out of date");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void The_check_fails_when_the_registry_changed_since_the_bindings_were_generated()
    {
        var root = Generate(out _);
        try
        {
            File.WriteAllText(
                Path.Combine(root, "tools", "Tools.Bindgen", "headers", "vulkan", "vk.xml"),
                Registry.Replace("value=\"256\" name=\"VK_MAX_NAME\"", "value=\"257\" name=\"VK_MAX_NAME\"", StringComparison.Ordinal));

            var (code, output) = Run("vulkan", "--check", "--repo", root);

            Assert.AreEqual(1, code);
            StringAssert.Contains(output, "Vulkan.");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void The_check_fails_when_a_committed_binding_is_missing_and_does_not_write_anything()
    {
        var root = MakeRepo();
        try
        {
            var (code, output) = Run("vulkan", "--check", "--repo", root);

            Assert.AreEqual(1, code);
            StringAssert.Contains(output, "missing");
            Assert.IsFalse(File.Exists(Generated(root, "Vulkan.Types.g.cs")), "--check never writes");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void The_check_ignores_line_endings_so_a_windows_checkout_compares_equal()
    {
        var root = Generate(out _);
        try
        {
            var path = Generated(root, "Vulkan.Functions.g.cs");
            File.WriteAllText(path, File.ReadAllText(path).Replace("\n", "\r\n", StringComparison.Ordinal));

            var (code, output) = Run("vulkan", "--check", "--repo", root);

            Assert.AreEqual(0, code, output);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void An_unknown_option_is_a_usage_error()
    {
        Assert.AreEqual(2, Run("vulkan", "--bogus").Code);
    }

    [TestMethod]
    public void A_command_the_registry_does_not_declare_is_an_error_that_names_it()
    {
        var root = MakeRepo(config: Config.Replace("vkDestroyBuffer", "vkNoSuchCommand", StringComparison.Ordinal));
        try
        {
            var (code, output) = Run("vulkan", "--repo", root);

            Assert.AreEqual(1, code);
            StringAssert.Contains(output, "vkNoSuchCommand");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void A_platform_type_with_no_override_is_an_error_that_says_how_to_map_it()
    {
        var registry = Registry.Replace("<member><type>VkSwapchainKHR</type> <name>oldSwapchain</name></member>", "<member><type>HWND</type> <name>window</name></member>", StringComparison.Ordinal);
        var root = MakeRepo(registry, Config.Replace("\"typeOverrides\": { \"HWND\": \"nint\" },", string.Empty, StringComparison.Ordinal));
        try
        {
            var (code, output) = Run("vulkan", "--repo", root);

            Assert.AreEqual(1, code);
            StringAssert.Contains(output, "HWND");
            StringAssert.Contains(output, "typeOverrides");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void The_committed_vulkan_bindings_match_the_pinned_registry_and_config()
    {
        var (code, output) = Run("vulkan", "--check", "--repo", RepoRoot());

        Assert.AreEqual(0, code, output);
    }

    internal static string RepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DotNetGE.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (DotNetGE.slnx) was not found above " + AppContext.BaseDirectory);
    }
}
