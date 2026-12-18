using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace DotNetGE.FrameBench;

/// <summary>One GPU a Backend ran on: the Backend, the adapter's name and kind, and the display driver's version where the OS names it.</summary>
public sealed record GpuIdentity(string Backend, string Adapter, string Kind, string Driver);

/// <summary>
/// Where a result was measured: the CPU, the OS, the runtime and each GPU the run used. Every result carries it, because a frame time means nothing without it. Nothing here is a machine or user name.
/// The RHI does not report a driver version, so it is read from the OS where that is possible (the display class key of the Windows registry, matched by the adapter's name) and is <c>unknown</c> elsewhere.
/// </summary>
public sealed record HardwareIdentity(string Cpu, int LogicalProcessors, string Os, string Architecture, string Runtime, IReadOnlyList<GpuIdentity> Gpus)
{
    /// <summary>The identity of this machine, with <paramref name="gpus"/> as the GPUs the run used.</summary>
    public static HardwareIdentity Current(IReadOnlyList<GpuIdentity> gpus) => new(
        CpuName(),
        Environment.ProcessorCount,
        RuntimeInformation.OSDescription,
        RuntimeInformation.OSArchitecture.ToString(),
        RuntimeInformation.FrameworkDescription,
        gpus);

    /// <summary>The display driver version of the adapter called <paramref name="adapter"/>, or <c>unknown</c>.</summary>
    public static string DriverVersion(string adapter)
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsDriverVersion(adapter) ?? "unknown";
        }

        return "unknown";
    }

    /// <summary>The CPU's marketing name, or its architecture when the OS does not give one.</summary>
    public static string CpuName()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return WindowsCpuName() ?? RuntimeInformation.ProcessArchitecture.ToString();
            }

            if (OperatingSystem.IsLinux() && File.Exists("/proc/cpuinfo"))
            {
                foreach (var line in File.ReadLines("/proc/cpuinfo"))
                {
                    if (line.StartsWith("model name", StringComparison.Ordinal) && line.IndexOf(':', StringComparison.Ordinal) is var colon and >= 0)
                    {
                        return line[(colon + 1)..].Trim();
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // The name is a label; a machine that will not tell it is still measured.
        }

        return RuntimeInformation.ProcessArchitecture.ToString();
    }

    [SupportedOSPlatform("windows")]
    private static string? WindowsCpuName()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return (key?.GetValue("ProcessorNameString") as string)?.Trim();
    }

    [SupportedOSPlatform("windows")]
    private static string? WindowsDriverVersion(string adapter)
    {
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (classKey is null)
            {
                return null;
            }

            foreach (var name in classKey.GetSubKeyNames())
            {
                try
                {
                    using var device = classKey.OpenSubKey(name);
                    if (device?.GetValue("DriverDesc") is string description && description == adapter && device.GetValue("DriverVersion") is string version)
                    {
                        return version;
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    // A device key that cannot be read (the class also holds a Properties key) is skipped, not the whole search.
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Without access to the registry the driver is simply unknown.
        }

        return null;
    }
}
