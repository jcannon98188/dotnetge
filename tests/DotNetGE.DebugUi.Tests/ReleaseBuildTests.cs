using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.DebugUi.Tests;

/// <summary>The Debug UI is a dev tool and is absent from Release builds (ADR 0012, ADR 0029): its source is not compiled, so the Release assembly has no types at all.</summary>
[TestClass]
public sealed class ReleaseBuildTests
{
    [TestMethod]
    public void A_Release_build_of_the_Debug_UI_has_no_types_and_this_build_of_it_has_the_service()
    {
        var root = FindRoot();
        var output = Path.Combine(Path.GetTempPath(), "dotnetge-release-debugui-" + Guid.NewGuid().ToString("N"));
        try
        {
            var psi = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var arg in new[] { "build", "src/DebugUi/DotNetGE.DebugUi.csproj", "-c", "Release", "-o", output, "-nologo", "-v:minimal", "-nodeReuse:false", "--disable-build-servers" })
            {
                psi.ArgumentList.Add(arg);
            }

            psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
            // The Release builds of the Debug UI, Core and Particles tests (run in parallel by dotnet test) share the obj folders of the projects they build, so one at a time.
            using var gate = new Mutex(initiallyOwned: false, "DotNetGE.ReleaseBuildTests");
            gate.WaitOne();
            using var process = Process.Start(psi)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            gate.ReleaseMutex();
            Assert.AreEqual(0, process.ExitCode, "the Release build of the Debug UI must succeed, with the API analyzer satisfied by there being no API file:" + Environment.NewLine + stdout.Result + stderr.Result);

            var release = Types(Path.Combine(output, "DotNetGE.DebugUi.dll"));
            Assert.IsFalse(release.Exists(t => t.StartsWith("DotNetGE.DebugUi.", StringComparison.Ordinal)), "a Release build of the Debug UI has no Debug UI types: " + string.Join(", ", release));
            Assert.IsFalse(release.Contains("DotNetGE.DebugUi.DebugUiService"), "DebugUiService is not in a Release build");

#if DOTNETGE_DEBUGUI
            var here = Types(typeof(DotNetGE.DebugUi.DebugUiService).Assembly.Location);
            Assert.IsTrue(here.Contains("DotNetGE.DebugUi.DebugUiService"), "this (non-Release) build of the Debug UI has the service");
            Assert.IsTrue(here.Contains("DotNetGE.DebugUi.DebugUiFrame"), "and the frame the panels draw into");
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

    private static List<string> Types(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var names = new List<string>();
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            var name = reader.GetString(type.Name);
            if (name == "<Module>")
            {
                continue;
            }

            names.Add(reader.GetString(type.Namespace) + "." + name);
        }

        return names;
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
