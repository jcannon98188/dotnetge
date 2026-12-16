using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>
/// Case helpers for the managed DXIL backend: compile WGSL, emit the containers, validate them with <c>dxv</c> (the DXC validator, the Oracle for "all
/// emitted DXIL is valid") and compile the equivalent HLSL with <c>dxc</c> (the Oracle for the parts that are derived from the module, ADR 0020).
/// </summary>
internal static class Dxil
{
    public static DxilResult Emit(string wgsl)
    {
        var result = Wgsl.Accepts(wgsl);
        return DxilBackend.Emit(result.Module!);
    }

    /// <summary>The Shader emits without diagnostics and every container is accepted by the validator.</summary>
    public static IReadOnlyList<DxilShader> EmitsValid(string wgsl)
    {
        var emitted = Emit(wgsl);
        Assert.True(emitted.Succeeded, "expected the Shader to emit but it was rejected:\n" + Describe(emitted) + "\n--- source ---\n" + wgsl);
        foreach (var shader in emitted.Shaders)
        {
            if (Environment.GetEnvironmentVariable("DOTNETGE_DXIL_DUMP") is { Length: > 0 } dump)
            {
                File.WriteAllBytes(Path.Combine(dump, shader.Name + ".dxil"), shader.Container);
            }

            var error = ValidationError(shader.Container);
            Assert.True(error is null, "dxv rejected '" + shader.Name + "':\n" + error + "\n--- disassembly ---\n" + Disassemble(shader.Container) + "\n--- source ---\n" + wgsl);
        }

        return emitted.Shaders;
    }

    /// <summary>The backend rejects the Shader with a diagnostic carrying the stable <paramref name="name"/>.</summary>
    public static DxilResult Rejects(string wgsl, string name)
    {
        var emitted = Emit(wgsl);
        Assert.False(emitted.Succeeded, "expected the backend to reject the Shader with " + name + " but it emitted:\n" + wgsl);
        Assert.True(emitted.Diagnostics.Any(d => d.Name == name), "expected a diagnostic named " + name + " but got:\n" + Describe(emitted) + "\n--- source ---\n" + wgsl);
        return emitted;
    }

    public static string Describe(DxilResult result) => string.Join("\n", result.Diagnostics.Select(d => d.ToString()));

    /// <summary>The parts of a container by four-character code.</summary>
    public static Dictionary<string, byte[]> Parts(byte[] container)
    {
        Assert.True(container.Length >= 32 && Encoding.ASCII.GetString(container, 0, 4) == "DXBC", "not a DXBC container");
        var parts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(container.AsSpan(28));
        for (var i = 0; i < count; i++)
        {
            var offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(container.AsSpan(32 + (i * 4)));
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(container.AsSpan(offset + 4));
            parts[Encoding.ASCII.GetString(container, offset, 4)] = container.AsSpan(offset + 8, size).ToArray();
        }

        return parts;
    }

    // ---- the DXC Oracle -----------------------------------------------------------------------------------------------------

    /// <summary>The directory of the fetched DXC release (it holds dxc and dxv); a missing Oracle fails CI and throws locally, as every Oracle does (ADR 0020).</summary>
    public static string ToolDirectory => Path.GetDirectoryName(OracleCache.RequireExecutable("dxc"))!;

    /// <summary>Validates a container with <c>dxv</c>; null when it is valid.</summary>
    public static string? ValidationError(byte[] container)
    {
        var file = WriteTemp(container, ".dxil");
        try
        {
            var run = Run(Path.Combine(ToolDirectory, OperatingSystem.IsWindows() ? "dxv.exe" : "dxv"), Quote(file));
            return run.ExitCode == 0 && run.Output.Contains("Validation succeeded", StringComparison.Ordinal) ? null : run.Output;
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>The container DXC compiles <paramref name="hlsl"/> to (shader model 6.0, the entry point <paramref name="entry"/>, the stage <paramref name="profile"/>).</summary>
    public static byte[] Dxc(string hlsl, string entry, string profile)
    {
        var source = WriteTemp(Encoding.UTF8.GetBytes(hlsl), ".hlsl");
        var output = Path.ChangeExtension(source, ".dxil");
        try
        {
            var run = Run(OracleCache.RequireExecutable("dxc"), "-nologo -T " + profile + " -E " + entry + " -Fo " + Quote(output) + " " + Quote(source));
            Assert.True(run.ExitCode == 0 && File.Exists(output), "dxc failed:\n" + run.Output + "\n--- source ---\n" + hlsl);
            return File.ReadAllBytes(output);
        }
        finally
        {
            File.Delete(source);
            File.Delete(output);
        }
    }

    /// <summary>DXC's disassembly of a container.</summary>
    public static string Disassemble(byte[] container)
    {
        var file = WriteTemp(container, ".dxil");
        try
        {
            return Run(OracleCache.RequireExecutable("dxc"), "-nologo -dumpbin " + Quote(file)).Output;
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>
    /// Asserts that every part the container derives from the module (the shader feature info, the input and output signatures and the pipeline state
    /// validation part) is byte-identical to the one DXC derives from the equivalent HLSL.
    /// </summary>
    public static void AssertDerivedPartsMatchDxc(byte[] ours, byte[] theirs, string what)
    {
        var ourParts = Parts(ours);
        var theirParts = Parts(theirs);
        foreach (var name in new[] { "SFI0", "ISG1", "OSG1", "PSV0" })
        {
            Assert.True(theirParts.ContainsKey(name), "dxc produced no " + name + " part for " + what);
            Assert.True(ourParts.ContainsKey(name), "the backend produced no " + name + " part for " + what);
            Assert.True(
                ourParts[name].AsSpan().SequenceEqual(theirParts[name]),
                what + ": the " + name + " part differs from dxc's\n  ours: " + Convert.ToHexString(ourParts[name]) + "\n  dxc:  " + Convert.ToHexString(theirParts[name])
                + "\n--- ours ---\n" + Disassemble(ours) + "\n--- dxc ---\n" + Disassemble(theirs));
        }
    }

    private static string Quote(string path) => "\"" + path + "\"";

    private static string WriteTemp(byte[] bytes, string extension)
    {
        var file = Path.Combine(Path.GetTempPath(), "dotnetge-" + Guid.NewGuid().ToString("N") + extension);
        File.WriteAllBytes(file, bytes);
        return file;
    }

    private static (int ExitCode, string Output) Run(string tool, string arguments)
    {
        var start = new ProcessStartInfo(tool, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("could not start " + tool);
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output + error.Result);
    }
}
