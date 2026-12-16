using System;
using System.Runtime.InteropServices;
using DotNetGE.Platform.Desktop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Platform.Desktop.Tests;

/// <summary>
/// The tests that load the pinned SDL3 library need it next to the test binary (eng/Sdl3Native.targets puts it there, from the Oracle cache or, on
/// Linux, from a build of the pinned source). Missing on a developer machine, such a test is skipped loudly; under CI (ADR 0020) it fails. Only the
/// RIDs with a native pack are supported: win-x64 and linux-x64.
/// </summary>
internal static class Sdl3Requirement
{
    private static string? s_problem;
    private static bool s_checked;

    public static bool IsCi => Environment.GetEnvironmentVariable("CI") is { } value && (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1");

    public static bool HostHasNativePack =>
        RuntimeInformation.ProcessArchitecture == Architecture.X64 && (OperatingSystem.IsWindows() || OperatingSystem.IsLinux());

    /// <summary>Returns when SDL3 is loaded; otherwise skips the running test (developer machine) or fails it (CI).</summary>
    public static void Require()
    {
        if (!HostHasNativePack)
        {
            Assert.Inconclusive($"SKIPPED: there is no SDL3 native pack for {RuntimeInformation.RuntimeIdentifier}; the desktop layer ships for win-x64 and linux-x64 only.");
        }

        if (!s_checked)
        {
            s_checked = true;
            s_problem = Sdl3Loader.TryLoad(null, out var error) ? null : error;
        }

        if (s_problem is not null)
        {
            var message = "The SDL3 native library could not be loaded: " + s_problem + " Fetch it with: dotnet run --project eng/Build -- oracles fetch sdl3-win-x64 sdl3-source, then rebuild this project.";
            if (IsCi)
            {
                Assert.Fail("A missing native library fails CI (ADR 0020). " + message);
            }

            Assert.Inconclusive("SKIPPED: " + message);
        }
    }
}
