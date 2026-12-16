using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Tools.DevLauncher;

namespace DotNetGE.Tests.DevLauncher;

/// <summary>
/// One test's workspace: a temporary directory holding the module file, and a log the module's Systems append to. The log is reached through <see cref="AppContext"/> data, which every
/// load context shares, so a build's Systems and the test see the same list without the test referring to any type of the module.
/// </summary>
internal sealed class Sandbox : IDisposable
{
    public static readonly TimeSpan Step = TimeSpan.FromMilliseconds(16);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "dotnetge-devlauncher-" + Guid.NewGuid().ToString("N"));
    private readonly string _key = "dotnetge.devlauncher." + Guid.NewGuid().ToString("N");

    public Sandbox()
    {
        Directory.CreateDirectory(_directory);
        Log = [];
        AppContext.SetData(_key, Log);
    }

    /// <summary>What the module's Systems wrote with <c>Probe.Log</c>.</summary>
    public List<string> Log { get; }

    /// <summary>The module file.</summary>
    public string ModulePath => Path.Combine(_directory, "TestGame.dll");

    /// <summary>Compiles <paramref name="source"/> over the module file. <c>__LOG__</c> in the source becomes this sandbox's log key.</summary>
    public void Build(string source, string path = "")
    {
        ModuleCompiler.Build(path.Length == 0 ? ModulePath : path, source.Replace("__LOG__", _key, StringComparison.Ordinal));
    }

    /// <summary>Runs <paramref name="count"/> Frames of <paramref name="game"/>, continuing from the Frames it has run.</summary>
    public static void RunFrames(Game game, int count)
    {
        var surface = new SurfaceDescription(640, 480);
        for (var i = 0; i < count; i++)
        {
            var frame = game.Services.Get<TimeService>().FrameCount + 1;
            game.Frame(new FrameRequest(Step * frame, surface), InputBatch.Empty);
        }
    }

    /// <summary>The World's Snapshot bytes: equal Worlds give equal bytes.</summary>
    public static byte[] WorldBytes(DevHost host) => host.Game.Worlds[0].TakeSnapshot().Bytes.ToArray();

    public static long FrameOf(DevHost host) => host.Game.Services.Get<TimeService>().FrameCount;

    public void Dispose()
    {
        AppContext.SetData(_key, null);
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public IEnumerable<string> LogLines(string prefix) => Log.Where(l => l.StartsWith(prefix, StringComparison.Ordinal));
}
