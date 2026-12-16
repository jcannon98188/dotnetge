using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Particles.Tests;

/// <summary>The readback hook is test-only and is absent from Release builds (ADR 0014, ADR 0020): its source is not compiled, so neither its type nor the renderer's method that reads the pool back exist.</summary>
[TestClass]
public sealed class ReleaseBuildTests
{
    private const string HookType = "DotNetGE.Particles.ParticleReadback";
    private const string RendererType = "DotNetGE.Particles.ParticleRenderer";
    private const string HookMethod = "ReadPool";

    [TestMethod]
    public void A_Release_build_of_Particles_has_no_readback_hook_and_this_build_of_it_does()
    {
        var root = FindRoot();
        var output = Path.Combine(Path.GetTempPath(), "dotnetge-release-particles-" + Guid.NewGuid().ToString("N"));
        try
        {
            var psi = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var arg in new[] { "build", "src/Particles/DotNetGE.Particles.csproj", "-c", "Release", "-o", output, "-nologo", "-v:minimal", "-nodeReuse:false", "--disable-build-servers" })
            {
                psi.ArgumentList.Add(arg);
            }

            psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
            // The Release-build tests of Particles, Core and the Debug UI (run in parallel by dotnet test) share the obj folders of the projects they build, so one at a time.
            using var gate = new System.Threading.Mutex(initiallyOwned: false, "DotNetGE.ReleaseBuildTests");
            gate.WaitOne();
            using var process = Process.Start(psi)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            gate.ReleaseMutex();
            Assert.AreEqual(0, process.ExitCode, "the Release build of Particles must succeed, with the API analyzer satisfied by the Release API files:" + Environment.NewLine + stdout.Result + stderr.Result);

            var release = Inspect(Path.Combine(output, "DotNetGE.Particles.dll"));
            Assert.IsFalse(release.Types.Contains(HookType), "ParticleReadback is not in a Release build");
            Assert.IsFalse(release.RendererMethods.Contains(HookMethod), "ParticleRenderer.ReadPool is not in a Release build");
            Assert.IsFalse(release.Types.Contains("DotNetGE.Particles.ParticleSlot"), "the slot a readback parses is not in a Release build");
            Assert.IsTrue(release.Types.Contains(RendererType), "the renderer itself is in every build");
            Assert.IsTrue(release.RendererMethods.Contains("Simulate"), "the renderer's GPU step is in every build");

#if DOTNETGE_PARTICLE_READBACK
            var here = Inspect(typeof(ParticleRenderer).Assembly.Location);
            Assert.IsTrue(here.Types.Contains(HookType), "this (non-Release) build of Particles has the readback hook");
            Assert.IsTrue(here.RendererMethods.Contains(HookMethod), "this (non-Release) build of Particles can read the pool back");
#endif
        }
        finally
        {
            if (Directory.Exists(output))
            {
                Directory.Delete(output, recursive: true);
            }
        }
    }

    private static (HashSet<string> Types, HashSet<string> RendererMethods) Inspect(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var methods = new HashSet<string>(StringComparer.Ordinal);
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            var name = reader.GetString(type.Namespace) + "." + reader.GetString(type.Name);
            names.Add(name);
            if (name == RendererType)
            {
                foreach (var method in type.GetMethods())
                {
                    methods.Add(reader.GetString(reader.GetMethodDefinition(method).Name));
                }
            }
        }

        return (names, methods);
    }

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DotNetGE.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("DotNetGE.slnx was not found above " + AppContext.BaseDirectory);
    }
}
