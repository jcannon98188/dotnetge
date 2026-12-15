#if DOTNETGE_RECORDER
using System;
using System.Collections.Generic;
using System.IO;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;
using DotNetGE.Recordings.Cases;

namespace DotNetGE.Recordings.Tests;

/// <summary>
/// Makes the committed Recording corpus (tests/recordings/game) with the real recorder, from scripted sessions on the headless layer's virtual clock, so
/// the same code gives the same bytes every time. The corpus is regression data: <see cref="CorpusTests"/> fails when what this makes differs from what
/// is committed, and a deliberate change (a new Game behaviour, a new record version) is committed by running the tests with
/// <c>DOTNETGE_UPDATE_RECORDINGS=1</c>.
/// </summary>
internal static class CorpusGenerator
{
    public const string RelativeDirectory = "tests/recordings/game";

    public static IReadOnlyDictionary<string, byte[]> Generate() => new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
    {
        ["tally-startup.dnrec"] = Record(spawnInStartup: true, new GameOptions(), layer => Scenario.Run(layer, operation => operation())).ToBytes(),
        ["tally-snapshot.dnrec"] = Record(spawnInStartup: false, new GameOptions(), layer => Scenario.Run(layer, operation => operation())).ToBytes(),
        ["tally-30hz.dnrec"] = Record(spawnInStartup: true, new GameOptions { FixedUpdatesPerSecond = 30, MaxFixedUpdatesPerFrame = 2 }, layer => Scenario.Run(layer, operation => operation())).ToBytes(),
        ["tally-legacy-v1.dnrec"] = LegacyFormat.WriteFrameVersion1(Record(spawnInStartup: true, new GameOptions(), Plain)),
    };

    /// <summary>Records a session of a Tally Game with the recorder, from before its first Frame.</summary>
    public static Recording Record(bool spawnInStartup, GameOptions options, Action<HeadlessPlatformLayer> drive)
    {
        using var game = TallyGame.Create(options, spawnInStartup);
        using var recorder = new FrameRecorder(game);
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);
        drive(layer);
        return recorder.Finish();
    }

    /// <summary>A session without a suspension, which Frame version 1 could carry: input, text and a Surface change.</summary>
    private static void Plain(HeadlessPlatformLayer layer)
    {
        layer.ScriptInput(TimeSpan.FromMilliseconds(40), new InputEvent(InputEventKind.KeyDown, TimeSpan.FromMilliseconds(40), 70));
        layer.ScriptText(TimeSpan.FromMilliseconds(70), "legacy");
        for (var i = 0; i < 8; i++)
        {
            layer.Step(Scenario.Frame);
        }

        layer.Resize(1024, 768, 1.5f);
        layer.ScriptInput(layer.Clock + Scenario.Frame, new InputEvent(InputEventKind.KeyDown, layer.Clock + Scenario.Frame, 71));
        for (var i = 0; i < 10; i++)
        {
            layer.Step(Scenario.Frame);
        }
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
