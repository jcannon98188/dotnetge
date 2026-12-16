#if DOTNETGE_RECORDER
using System;
using System.Collections.Generic;
using System.IO;
using CrateDash.Cases;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;

namespace CrateDash.Tests;

/// <summary>
/// Makes the sample's committed Recording corpus (tests/recordings/crate-dash) with the real recorder from the scripted session on the headless layer's virtual clock, so the same code gives
/// the same bytes every time. The corpus is regression data: <see cref="CorpusTests"/> fails when what this makes differs from what is committed, and a deliberate change (a new rule, a
/// new Component) is committed by running the tests with <c>DOTNETGE_UPDATE_RECORDINGS=1</c>.
/// </summary>
internal static class CorpusGenerator
{
    public const string RelativeDirectory = "tests/recordings/crate-dash";

    public static IReadOnlyDictionary<string, byte[]> Generate() => new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
    {
        ["crate-dash-session.dnrec"] = RecordSession().ToBytes(),
    };

    /// <summary>Records the scripted session of a Game built the way a Launcher builds it, from before its first Frame.</summary>
    public static Recording RecordSession()
    {
        using var host = new CrateDashHost(CrateDashHost.DefaultOptions(), new CrateDashOptions());
        using var recorder = new FrameRecorder(host.Game);
        var layer = new HeadlessPlatformLayer();
        layer.Run(host.Game);
        Session.Run(host, layer, operation => operation());
        return recorder.Finish();
    }

    /// <summary>The repository root, found from the test's own location.</summary>
    public static string RepoRoot()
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
#endif
