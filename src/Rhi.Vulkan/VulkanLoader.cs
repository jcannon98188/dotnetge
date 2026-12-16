using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using DotNetGE.Bindings.Vulkan;

namespace DotNetGE.Rhi.Vulkan;

/// <summary>
/// Finds and loads the Vulkan loader library and hands its export lookup to the generated bindings, which never load anything themselves (ADR 0007).
/// The loader is a system component (a GPU driver install provides it), so the system's own search comes first; a copy next to the application is looked for
/// after it. Loading is idempotent and safe to call from several threads.
/// </summary>
internal static class VulkanLoader
{
    private static readonly object s_gate = new();

    /// <summary>The file name of the Vulkan loader on this operating system.</summary>
    public static string LibraryFileName =>
        OperatingSystem.IsWindows() ? "vulkan-1.dll" : OperatingSystem.IsMacOS() ? "libvulkan.1.dylib" : "libvulkan.so.1";

    /// <summary>
    /// The places to look, in order. An explicit <paramref name="path"/> is the only place when it is given (a test or a launcher that knows where the library is
    /// must not silently get another one). Otherwise: the bare file name, which hands the search to the operating system, then next to the application.
    /// </summary>
    public static IEnumerable<string> Candidates(string? path)
    {
        if (path is not null)
        {
            yield return path;
            yield break;
        }

        yield return LibraryFileName;
        yield return Path.Combine(AppContext.BaseDirectory, LibraryFileName);
        if (OperatingSystem.IsMacOS())
        {
            yield return "libMoltenVK.dylib";
        }
    }

    /// <summary>Loads the Vulkan loader from the first place that has it. True when the bindings' global commands are loaded (already, or now); otherwise false with an error naming every place tried.</summary>
    public static bool TryLoad(string? path, out string error)
    {
        lock (s_gate)
        {
            if (Vk.IsGlobalLoaded)
            {
                error = string.Empty;
                return true;
            }

            var problems = new List<string>();
            foreach (var candidate in Candidates(path))
            {
                if (TryLoadFrom(candidate, out var problem))
                {
                    error = string.Empty;
                    return true;
                }

                problems.Add(problem);
            }

            error = "The Vulkan loader was not found. Tried: " + string.Join("; ", problems) + ". Install a GPU driver that provides Vulkan (or the Vulkan runtime).";
            return false;
        }
    }

    private static bool TryLoadFrom(string path, out string error)
    {
        if (Path.IsPathRooted(path) && !File.Exists(path))
        {
            error = "'" + path + "' does not exist";
            return false;
        }

        nint handle;
        try
        {
            if (!NativeLibrary.TryLoad(path, out handle))
            {
                error = "'" + path + "' could not be loaded";
                return false;
            }
        }
        catch (Exception e) when (e is ArgumentException or BadImageFormatException)
        {
            error = "'" + path + "' could not be loaded (" + e.Message + ")";
            return false;
        }

        try
        {
            Vk.LoadGlobal(name => NativeLibrary.TryGetExport(handle, name, out var address) ? address : 0);
        }
        catch (EntryPointNotFoundException e)
        {
            NativeLibrary.Free(handle);
            error = "'" + path + "' is not a Vulkan loader (" + e.Message + ")";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>Loads the Vulkan loader or throws <see cref="InvalidOperationException"/> whose message names every place that was tried.</summary>
    public static void EnsureLoaded(string? path)
    {
        if (!TryLoad(path, out var error))
        {
            throw new InvalidOperationException(error);
        }
    }

    /// <summary>Binds every instance-level and device-level command of <paramref name="instance"/> into the bindings, serialised: the bindings' tables are process-wide.</summary>
    public static void BindInstance(VkInstance instance)
    {
        lock (s_gate)
        {
            Vk.Load(instance);
        }
    }
}
