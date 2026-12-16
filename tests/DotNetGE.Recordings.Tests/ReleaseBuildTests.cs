using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using DotNetGE.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Recordings.Tests;

/// <summary>The recorder is a dev tool and is absent from Release builds (ADR 0020, ADR 0029): the source is not compiled and the Game carries no hook for it.</summary>
[TestClass]
public sealed class ReleaseBuildTests
{
    private const string RecorderType = "DotNetGE.Recordings.FrameRecorder";

    [TestMethod]
    public void A_Release_build_of_Core_has_no_recorder_and_this_build_of_it_does()
    {
        var root = FindRoot();
        var output = Path.Combine(Path.GetTempPath(), "dotnetge-release-core-" + Guid.NewGuid().ToString("N"));
        try
        {
            var psi = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var arg in new[] { "build", "src/Core/DotNetGE.Core.csproj", "-c", "Release", "-o", output, "-nologo", "-v:minimal", "-nodeReuse:false", "--disable-build-servers" })
            {
                psi.ArgumentList.Add(arg);
            }

            psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
            // The Release-build tests of Core, Particles and the Debug UI (run in parallel by dotnet test) share the obj folders of the projects they build, so one at a time.
            using var gate = new System.Threading.Mutex(initiallyOwned: false, "DotNetGE.ReleaseBuildTests");
            gate.WaitOne();
            using var process = Process.Start(psi)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            gate.ReleaseMutex();
            Assert.AreEqual(0, process.ExitCode, "the Release build of Core must succeed, with the API analyzer satisfied by the Release API files:" + Environment.NewLine + stdout.Result + stderr.Result);

            var release = Types(Path.Combine(output, "DotNetGE.Core.dll"));
            Assert.IsFalse(release.Contains(RecorderType), "FrameRecorder is not in a Release build");
            Assert.IsFalse(release.Contains("DotNetGE.Recordings.RecorderOptions"), "RecorderOptions is not in a Release build");
            Assert.IsTrue(release.Contains("DotNetGE.Recordings.Recording"), "the Recording format and replay input stay in every build");
            Assert.IsTrue(release.Contains("DotNetGE.Recordings.WorldHash"), "the World hash replay compares stays in every build");

#if DOTNETGE_RECORDER
            var here = Types(typeof(Game).Assembly.Location);
            Assert.IsTrue(here.Contains(RecorderType), "this (non-Release) build of Core has the recorder");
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

    private static HashSet<string> Types(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            names.Add(reader.GetString(type.Namespace) + "." + reader.GetString(type.Name));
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
