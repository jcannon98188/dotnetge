using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>One decoded SPIR-V instruction: its opcode and the operand words after the opcode word.</summary>
internal readonly record struct SpirvInstruction(int Op, uint[] Operands);

/// <summary>
/// Case helpers for the SPIR-V backend: compile WGSL, emit SPIR-V, decode the words for assertions and run the module through
/// <c>spirv-val</c> (the Khronos validator, the Oracle for "all emitted SPIR-V is valid", ADR 0020).
/// </summary>
internal static class Spirv
{
    /// <summary>The validator's target environment: Vulkan 1.1 is the SPIR-V 1.3 baseline the backend emits.</summary>
    public const string Target = "vulkan1.1";

    public static SpirvResult Emit(string wgsl, SpirvOptions? options = null)
    {
        var result = Wgsl.Accepts(wgsl);
        return SpirvBackend.Emit(result.Module!, options);
    }

    /// <summary>The Shader emits without diagnostics and the module is valid.</summary>
    public static uint[] EmitsValid(string wgsl, SpirvOptions? options = null)
    {
        var emitted = Emit(wgsl, options);
        Assert.True(emitted.Succeeded, "expected the Shader to emit but it was rejected:\n" + Describe(emitted) + "\n--- source ---\n" + wgsl);
        AssertValid(emitted.Words!, wgsl, options);
        return emitted.Words!;
    }

    /// <summary>The backend rejects the Shader with a diagnostic carrying the stable <paramref name="name"/>.</summary>
    public static SpirvResult Rejects(string wgsl, string name)
    {
        var emitted = Emit(wgsl);
        Assert.False(emitted.Succeeded, "expected the backend to reject the Shader with " + name + " but it emitted:\n" + wgsl);
        Assert.True(emitted.Diagnostics.Any(d => d.Name == name), "expected a diagnostic named " + name + " but got:\n" + Describe(emitted) + "\n--- source ---\n" + wgsl);
        return emitted;
    }

    public static string Describe(SpirvResult result) => string.Join("\n", result.Diagnostics.Select(d => d.ToString()));

    /// <summary>The instructions after the 5-word header.</summary>
    public static List<SpirvInstruction> Decode(uint[] words)
    {
        Assert.True(words.Length >= 5, "a module has at least its 5-word header");
        Assert.Equal(0x07230203u, words[0]);
        var list = new List<SpirvInstruction>();
        var at = 5;
        while (at < words.Length)
        {
            var count = (int)(words[at] >> 16);
            Assert.True(count >= 1 && at + count <= words.Length, "instruction at word " + at + " has the length " + count + " that runs past the module end");
            list.Add(new SpirvInstruction((int)(words[at] & 0xFFFF), words[(at + 1)..(at + count)]));
            at += count;
        }

        return list;
    }

    /// <summary>A literal string operand, as OpName and OpEntryPoint carry it, starting at <paramref name="start"/>.</summary>
    public static string StringAt(uint[] operands, int start)
    {
        var bytes = new List<byte>();
        for (var i = start; i < operands.Length; i++)
        {
            for (var b = 0; b < 4; b++)
            {
                var value = (byte)(operands[i] >> (8 * b));
                if (value == 0)
                {
                    return Encoding.UTF8.GetString(bytes.ToArray());
                }

                bytes.Add(value);
            }
        }

        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    /// <summary>The names of the module's entry points with their execution model.</summary>
    public static List<(int Model, string Name)> EntryPoints(uint[] words) =>
        Decode(words).Where(i => i.Op == 15).Select(i => ((int)i.Operands[0], StringAt(i.Operands, 2))).ToList();

    /// <summary>
    /// The uses of a decoration (OpDecorate and OpMemberDecorate): <see cref="SpirvInstruction.Operands"/> holds the literals after the decoration
    /// kind, so <c>Operands[0]</c> is a Location's number or a BuiltIn's kind.
    /// </summary>
    public static List<SpirvInstruction> Decorations(uint[] words, int decoration)
    {
        var found = new List<SpirvInstruction>();
        foreach (var instruction in Decode(words))
        {
            if (instruction.Op == 71 && instruction.Operands[1] == decoration)
            {
                found.Add(new SpirvInstruction(instruction.Op, instruction.Operands[2..]));
            }
            else if (instruction.Op == 72 && instruction.Operands[2] == decoration)
            {
                found.Add(new SpirvInstruction(instruction.Op, instruction.Operands[3..]));
            }
        }

        return found;
    }

    public static IEnumerable<int> Capabilities(uint[] words) => Decode(words).Where(i => i.Op == 17).Select(i => (int)i.Operands[0]);

    /// <summary>The module's disassembly (via spirv-dis when it is installed, otherwise a note).</summary>
    public static string Disassemble(uint[] words)
    {
        var tool = Find("spirv-dis");
        if (tool is null)
        {
            return "(spirv-dis is not installed)";
        }

        var file = WriteTemp(words);
        try
        {
            return Run(tool, "\"" + file + "\"").Output;
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>
    /// Validates the module with spirv-val. The validator is found from SPIRV_VAL, the Vulkan SDK (VULKAN_SDK) or PATH; when it is missing the Case
    /// fails in CI and prints a note locally, as every Oracle does (ADR 0020), after the always-on structural decode.
    /// </summary>
    public static void AssertValid(uint[] words, string source, SpirvOptions? options = null)
    {
        Decode(words);
        if (!HasValidator())
        {
            return;
        }

        var error = ValidationError(words, options);
        Assert.True(error is null, "spirv-val rejected the module:\n" + error + "\n--- disassembly ---\n" + Disassemble(words) + "\n--- source ---\n" + source);
    }

    /// <summary>
    /// Whether spirv-val is available. When it is missing the Case fails in CI and prints a note locally, as every Oracle does (ADR 0020).
    /// </summary>
    public static bool HasValidator()
    {
        if (Find("spirv-val") is not null)
        {
            return true;
        }

        var message = "spirv-val was not found (set SPIRV_VAL, install the Vulkan SDK, or put spirv-val on PATH); only the structural decode ran.";
        if (OracleCache.IsCi)
        {
            throw new CaseAssertionException("A missing Oracle fails CI (ADR 0020). " + message);
        }

        Console.Error.WriteLine("SKIPPED validation: " + message);
        return false;
    }

    /// <summary>The validator's complaint about the module, or null when it is valid. Requires <see cref="HasValidator"/>.</summary>
    public static string? ValidationError(uint[] words, SpirvOptions? options = null)
    {
        var tool = Find("spirv-val") ?? throw new InvalidOperationException("spirv-val is not available");
        var file = WriteTemp(words);
        try
        {
            var target = options is { MinorVersion: 4 } ? "vulkan1.1spv1.4" : options is { MinorVersion: 5 } ? "vulkan1.2" : Target;
            var run = Run(tool, "--target-env " + target + " --uniform-buffer-standard-layout \"" + file + "\"");
            return run.ExitCode == 0 ? null : run.Output;
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static string WriteTemp(uint[] words)
    {
        var bytes = new byte[words.Length * 4];
        for (var i = 0; i < words.Length; i++)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), words[i]);
        }

        var file = Path.Combine(Path.GetTempPath(), "dotnetge-" + Guid.NewGuid().ToString("N") + ".spv");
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

    private static readonly Dictionary<string, string?> s_tools = new(StringComparer.Ordinal);

    /// <summary>Finds a SPIRV-Tools executable by its base name.</summary>
    private static string? Find(string name)
    {
        lock (s_tools)
        {
            if (s_tools.TryGetValue(name, out var known))
            {
                return known;
            }

            var found = Locate(name);
            s_tools[name] = found;
            return found;
        }
    }

    private static string? Locate(string name)
    {
        var file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        if (name == "spirv-val" && Environment.GetEnvironmentVariable("SPIRV_VAL") is { Length: > 0 } explicitPath && File.Exists(explicitPath))
        {
            return explicitPath;
        }

        if (Environment.GetEnvironmentVariable("VULKAN_SDK") is { Length: > 0 } sdk)
        {
            var candidate = Path.Combine(sdk, OperatingSystem.IsWindows() ? "Bin" : "bin", file);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, file);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
