using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>The Tint command line (the <c>tint</c> Oracle of <c>eng/oracles/manifest.json</c>): compiles one entry point of a WGSL file to a SPIR-V module.</summary>
internal sealed class TintOracle
{
    private readonly string _executable;
    private readonly Dictionary<string, byte[]> _modules = new(StringComparer.Ordinal);

    private TintOracle(string executable)
    {
        _executable = executable;
    }

    /// <summary>
    /// Finds Tint in the Oracle cache. The Oracle is missing on a developer machine that did not fetch it (the Case is skipped, loudly) and fails CI that lacks it, as every Oracle does.
    /// The one exception is Linux arm64: Dawn publishes no Tint build for it, so the manifest has no entry and the differential cannot run there (the other image Cases still do).
    /// </summary>
    public static TintOracle Require()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
        {
            Assert.Skip("Dawn publishes no Tint build for linux-arm64, so there is no Tint to differ against on this platform (eng/oracles/manifest.json has win-x64 and linux-x64 only)");
        }

        return new TintOracle(OracleCache.RequireExecutable("tint"));
    }

    /// <summary>Compiles the entry point <paramref name="entryPoint"/> of <paramref name="wgslPath"/> to a SPIR-V module. Tint emits one entry point per module, so a draw needs two.</summary>
    public byte[] Compile(string wgslPath, string entryPoint)
    {
        var key = wgslPath + "#" + entryPoint;
        if (_modules.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var output = Path.Combine(Path.GetTempPath(), "dotnetge-tint-" + Guid.NewGuid().ToString("N") + ".spv");
        try
        {
            var start = new ProcessStartInfo(_executable)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            start.ArgumentList.Add("--format");
            start.ArgumentList.Add("spirv");
            start.ArgumentList.Add("--entry-point");
            start.ArgumentList.Add(entryPoint);
            start.ArgumentList.Add("-o");
            start.ArgumentList.Add(output);
            start.ArgumentList.Add(wgslPath);

            using var process = Process.Start(start) ?? throw new CaseAssertionException("Tint did not start: " + _executable);
            var standardOutput = process.StandardOutput.ReadToEndAsync();
            var standardError = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                throw new CaseAssertionException($"Tint rejected {Path.GetFileName(wgslPath)} entry point {entryPoint} (exit {process.ExitCode}): {standardOutput.Result} {standardError.Result}");
            }

            return _modules[key] = File.ReadAllBytes(output);
        }
        finally
        {
            File.Delete(output);
        }
    }
}
