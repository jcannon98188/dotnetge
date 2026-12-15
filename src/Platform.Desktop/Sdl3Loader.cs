using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using DotNetGE.Bindings.Sdl3;

namespace DotNetGE.Platform.Desktop;

/// <summary>
/// Finds and loads the SDL3 native library (ADR 0007) and hands its export lookup to the generated bindings, which never load anything themselves.
/// The pinned library ships in the per-RID native pack and sits next to the application (or under <c>runtimes/&lt;rid&gt;/native/</c> in a published
/// one); it is looked for there first, and the system's own search comes last. Loading is idempotent and safe to call from several threads.
/// </summary>
internal static unsafe class Sdl3Loader
{
    private static readonly object s_gate = new();

    /// <summary>The file name of the SDL3 library on this operating system.</summary>
    public static string LibraryFileName =>
        OperatingSystem.IsWindows() ? "SDL3.dll" : OperatingSystem.IsMacOS() ? "libSDL3.dylib" : "libSDL3.so.0";

    /// <summary>
    /// The places to look, in order. An explicit <paramref name="path"/> is the only place when it is given (a test or a launcher that knows where the
    /// library is must not silently get another one). Otherwise: next to the application, the native folder of a published application, and last the
    /// bare file name, which hands the search to the operating system.
    /// </summary>
    public static IEnumerable<string> Candidates(string? path)
    {
        if (path is not null)
        {
            yield return path;
            yield break;
        }

        yield return Path.Combine(AppContext.BaseDirectory, LibraryFileName);
        yield return Path.Combine(AppContext.BaseDirectory, "runtimes", HostRuntimeIdentifier, "native", LibraryFileName);
        yield return LibraryFileName;
    }

    /// <summary>The portable runtime identifier of this process (win-x64, linux-x64, osx-arm64, ...), the folder name under <c>runtimes/</c>.</summary>
    public static string HostRuntimeIdentifier
    {
        get
        {
            var os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
            var architecture = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "x64",
                Architecture.X86 => "x86",
                Architecture.Arm64 => "arm64",
                Architecture.Arm => "arm",
                var other => other.ToString().ToLowerInvariant(),
            };
            return os + "-" + architecture;
        }
    }

    /// <summary>
    /// Loads SDL3 from the first place in <see cref="Candidates"/> that has it. Returns true when the bindings are loaded (already, or now); otherwise
    /// false with <paramref name="error"/> naming every place that was tried.
    /// </summary>
    public static bool TryLoad(string? path, out string error)
    {
        lock (s_gate)
        {
            if (Sdl3.IsLoaded)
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

            error = "SDL3 was not found. Tried: " + string.Join("; ", problems) + ".";
            return false;
        }
    }

    /// <summary>Loads SDL3 from exactly <paramref name="path"/> (a file path, or a bare name for the system search) and binds it. On failure the error names the path.</summary>
    public static bool TryLoadFrom(string path, out string error)
    {
        lock (s_gate)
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
                Sdl3.Load(name => NativeLibrary.TryGetExport(handle, name, out var address) ? address : 0);
            }
            catch (EntryPointNotFoundException e)
            {
                NativeLibrary.Free(handle);
                error = "'" + path + "' is not the SDL3 this build was generated for (" + e.Message + ")";
                return false;
            }

            error = string.Empty;
            return true;
        }
    }

    /// <summary>Loads SDL3 or throws <see cref="InvalidOperationException"/> whose message names every place that was tried.</summary>
    public static void EnsureLoaded(string? path)
    {
        if (!TryLoad(path, out var error))
        {
            throw new InvalidOperationException(error);
        }
    }

    /// <summary>The name of the video driver SDL initialised (<c>windows</c>, <c>x11</c>, <c>wayland</c>, <c>dummy</c>, ...), or null before video is initialised.</summary>
    public static string? CurrentVideoDriver() => Utf8(Sdl3.SDL_GetCurrentVideoDriver());

    /// <summary>SDL's description of the last error on this thread.</summary>
    public static string LastError() => Utf8(Sdl3.SDL_GetError()) ?? string.Empty;

    /// <summary>Copies a null-terminated UTF-8 string SDL owns into a managed string; null for a null pointer.</summary>
    public static string? Utf8(byte* text) => text == null ? null : Marshal.PtrToStringUTF8((nint)text);
}
