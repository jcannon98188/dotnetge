using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DotNetGE.Bindings.Vulkan;

namespace DotNetGE.Rhi.Vulkan;

/// <summary>An array of null-terminated UTF-8 strings in native memory, for the <c>char**</c> parameters of Vulkan.</summary>
internal sealed unsafe class Utf8Strings : IDisposable
{
    private readonly nint[] _strings;
    private readonly nint _array;

    public Utf8Strings(IReadOnlyList<string> values)
    {
        _strings = new nint[values.Count];
        _array = Marshal.AllocHGlobal(Math.Max(1, values.Count) * sizeof(nint));
        for (var i = 0; i < values.Count; i++)
        {
            _strings[i] = Marshal.StringToCoTaskMemUTF8(values[i]);
            ((nint*)_array)[i] = _strings[i];
        }
    }

    public int Count => _strings.Length;

    public byte** Pointer => (byte**)_array;

    public void Dispose()
    {
        foreach (var s in _strings)
        {
            Marshal.FreeCoTaskMem(s);
        }

        Marshal.FreeHGlobal(_array);
    }
}

/// <summary>Helpers shared by the Vulkan code.</summary>
internal static unsafe class VulkanUtil
{
    /// <summary>The Vulkan 1.3 API version number: (variant 0, major 1, minor 3, patch 0).</summary>
    public const uint ApiVersion13 = (1u << 22) | (3u << 12);

    /// <summary>Copies a null-terminated UTF-8 string out of native memory.</summary>
    public static string Utf8(byte* text) => Marshal.PtrToStringUTF8((nint)text) ?? string.Empty;

    /// <summary>A name as the zero-terminated UTF-8 bytes Vulkan wants for a shader entry point.</summary>
    public static byte[] ZeroTerminated(string text)
    {
        var bytes = new byte[System.Text.Encoding.UTF8.GetByteCount(text) + 1];
        System.Text.Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }
}

/// <summary>
/// A <c>VkInstance</c> made for the Backend or for adapter enumeration: Vulkan 1.3, the surface extensions of this platform when the loader has them, and the
/// validation layer when asked for and installed.
/// </summary>
internal sealed unsafe class VulkanInstance : IDisposable
{
    private VulkanInstance(VkInstance handle, bool win32, bool xlib, bool wayland, bool validation)
    {
        Handle = handle;
        Win32Surface = win32;
        XlibSurface = xlib;
        WaylandSurface = wayland;
        ValidationEnabled = validation;
    }

    public VkInstance Handle { get; }

    /// <summary>True when the instance can make a surface for a window of the named kind.</summary>
    public bool Win32Surface { get; }

    public bool XlibSurface { get; }

    public bool WaylandSurface { get; }

    public bool ValidationEnabled { get; }

    /// <summary>True when any window system can present: the instance has <c>VK_KHR_surface</c> and a platform surface extension.</summary>
    public bool CanPresent => Win32Surface || XlibSurface || WaylandSurface;

    /// <summary>Creates an instance, loading the Vulkan loader first. Throws <see cref="InvalidOperationException"/> with the reason when it cannot.</summary>
    public static VulkanInstance Create(string? libraryPath, bool validation)
    {
        VulkanLoader.EnsureLoaded(libraryPath);
        KeepDriverResident();

        var available = InstanceExtensions();
        var enabled = new List<string>();
        var win32 = false;
        var xlib = false;
        var wayland = false;
        if (available.Contains("VK_KHR_surface"))
        {
            win32 = available.Contains("VK_KHR_win32_surface");
            xlib = available.Contains("VK_KHR_xlib_surface");
            wayland = available.Contains("VK_KHR_wayland_surface");
            if (win32 || xlib || wayland)
            {
                enabled.Add("VK_KHR_surface");
                if (win32)
                {
                    enabled.Add("VK_KHR_win32_surface");
                }

                if (xlib)
                {
                    enabled.Add("VK_KHR_xlib_surface");
                }

                if (wayland)
                {
                    enabled.Add("VK_KHR_wayland_surface");
                }
            }
        }

        var layers = new List<string>();
        if (validation && HasLayer("VK_LAYER_KHRONOS_validation"))
        {
            layers.Add("VK_LAYER_KHRONOS_validation");
        }

        using var extensionNames = new Utf8Strings(enabled);
        using var layerNames = new Utf8Strings(layers);
        var name = VulkanUtil.ZeroTerminated("DotNetGE");
        VkInstance instance;
        VkResult result;
        fixed (byte* pName = name)
        {
            var application = new VkApplicationInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_APPLICATION_INFO,
                pApplicationName = pName,
                pEngineName = pName,
                apiVersion = VulkanUtil.ApiVersion13,
            };
            var info = new VkInstanceCreateInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO,
                pApplicationInfo = &application,
                enabledExtensionCount = (uint)extensionNames.Count,
                ppEnabledExtensionNames = extensionNames.Pointer,
                enabledLayerCount = (uint)layerNames.Count,
                ppEnabledLayerNames = layerNames.Pointer,
            };
            result = Vk.vkCreateInstance(&info, null, &instance);
        }

        if (result == VkResult.VK_ERROR_INCOMPATIBLE_DRIVER)
        {
            throw new InvalidOperationException("The Vulkan driver does not support Vulkan 1.3, which the Vulkan Backend requires (dynamic rendering and synchronization2).");
        }

        if (result != VkResult.VK_SUCCESS)
        {
            throw new InvalidOperationException("vkCreateInstance failed: " + result + ".");
        }

        VulkanLoader.BindInstance(instance);
        return new VulkanInstance(instance, win32, xlib, wayland, layers.Count > 0);
    }

    private static readonly object s_residentGate = new();
    private static bool s_residentMade;

    /// <summary>True once the process's resident <c>VkInstance</c> exists (see <see cref="KeepDriverResident"/>); a test reads it.</summary>
    internal static bool DriverResident
    {
        get
        {
            lock (s_residentGate)
            {
                return s_residentMade;
            }
        }
    }

    /// <summary>
    /// Makes one bare <c>VkInstance</c> for the life of the process and never destroys it. On the NVIDIA driver a process that makes and drops many Backends crashes natively
    /// under CPU load (an access violation inside <c>vkCreateDevice</c>, <c>vkDestroyDevice</c> or <c>vkDestroyInstance</c>, from a jump to an unknown address) when each drop destroys the
    /// process's last instance. With one instance left alive the same loop did not crash, so the driver's process-wide state stays up across Backends (ADR 0046). The call is cheap and
    /// idempotent; if it fails, the instance the caller makes next fails the same way and reports it.
    /// </summary>
    private static void KeepDriverResident()
    {
        lock (s_residentGate)
        {
            if (s_residentMade)
            {
                return;
            }

            var info = new VkInstanceCreateInfo { sType = VkStructureType.VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO };
            VkInstance resident;
            s_residentMade = Vk.vkCreateInstance(&info, null, &resident) == VkResult.VK_SUCCESS;
        }
    }

    /// <summary>The physical devices the loader lists.</summary>
    public VkPhysicalDevice[] PhysicalDevices()
    {
        uint count = 0;
        Vk.vkEnumeratePhysicalDevices(Handle, &count, null);
        var devices = new VkPhysicalDevice[count];
        if (count > 0)
        {
            fixed (VkPhysicalDevice* p = devices)
            {
                Vk.vkEnumeratePhysicalDevices(Handle, &count, p);
            }
        }

        return devices;
    }

    public void Dispose() => Vk.vkDestroyInstance(Handle, null);

    private static HashSet<string> InstanceExtensions()
    {
        uint count = 0;
        Vk.vkEnumerateInstanceExtensionProperties(null, &count, null);
        var properties = new VkExtensionProperties[count];
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (count > 0)
        {
            fixed (VkExtensionProperties* p = properties)
            {
                Vk.vkEnumerateInstanceExtensionProperties(null, &count, p);
                for (var i = 0; i < count; i++)
                {
                    names.Add(VulkanUtil.Utf8(p[i].extensionName));
                }
            }
        }

        return names;
    }

    private static bool HasLayer(string layer)
    {
        uint count = 0;
        Vk.vkEnumerateInstanceLayerProperties(&count, null);
        var properties = new VkLayerProperties[count];
        if (count > 0)
        {
            fixed (VkLayerProperties* p = properties)
            {
                Vk.vkEnumerateInstanceLayerProperties(&count, p);
                for (var i = 0; i < count; i++)
                {
                    if (VulkanUtil.Utf8(p[i].layerName) == layer)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }
}
