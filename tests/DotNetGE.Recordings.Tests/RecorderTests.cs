#if DOTNETGE_RECORDER
using System;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings.Cases;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Recordings.Tests;

[TestClass]
public sealed class RecorderTests
{
    [TestMethod]
    public void A_recorded_session_replays_with_every_checkpoint_matching()
    {
        var recording = CorpusGenerator.Record(spawnInStartup: true, new GameOptions(), layer => Scenario.Run(layer, operation => operation()));

        Assert.AreEqual(Scenario.Frames, recording.Frames.Count);
        var result = ReplayCases.Replay(recording);
        Assert.IsTrue(result.Succeeded, result.Mismatch?.Detail);
        Assert.AreEqual(Scenario.Frames, result.CheckpointsVerified);
        Assert.AreEqual(Scenario.Frames, result.CommandSetsVerified);
    }

    [TestMethod]
    public void The_recorder_and_the_portable_capture_make_the_same_bytes()
    {
        var recorded = CorpusGenerator.Record(spawnInStartup: true, new GameOptions(), layer => Scenario.Run(layer, operation => operation()));
        using var capture = new Capture(spawnInStartup: true);

        CollectionAssert.AreEqual(recorded.ToBytes(), capture.RunScenario().ToBytes(), "the portable Cases build Recordings the recorder would have made");
    }

    [TestMethod]
    public void A_Game_that_already_holds_an_Entity_starts_the_Recording_from_a_Snapshot()
    {
        var recording = CorpusGenerator.Record(spawnInStartup: false, new GameOptions(), layer => Scenario.Run(layer, operation => operation()));

        Assert.IsTrue(recording.Start.HasSnapshot);
        Assert.IsTrue(ReplayCases.Replay(recording).Succeeded);
    }

    [TestMethod]
    public void A_Game_with_no_Entities_starts_the_Recording_without_a_Snapshot()
    {
        var recording = CorpusGenerator.Record(spawnInStartup: true, new GameOptions(), layer => Scenario.Run(layer, operation => operation()));

        Assert.IsFalse(recording.Start.HasSnapshot);
    }

    [TestMethod]
    public void The_options_choose_how_often_checkpoints_are_stored_and_whether_commands_are()
    {
        using var game = TallyGame.Create(new GameOptions(), spawnInStartup: true);
        using var recorder = new FrameRecorder(game, new RecorderOptions { CheckpointEvery = 3, RecordCommands = false });
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);
        for (var i = 0; i < 9; i++)
        {
            layer.Step(Scenario.Frame);
        }

        var frames = recorder.Finish().Frames;

        Assert.AreEqual(9, frames.Count);
        CollectionAssert.AreEqual(new[] { false, false, true, false, false, true, false, false, true }, frames.Select(f => f.WorldHash is not null).ToArray());
        Assert.IsTrue(frames.All(f => f.ExpectedCommands is null));
    }

    [TestMethod]
    public void Checkpoints_can_be_switched_off()
    {
        using var game = TallyGame.Create(new GameOptions(), spawnInStartup: true);
        using var recorder = new FrameRecorder(game, new RecorderOptions { CheckpointEvery = 0 });
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);
        layer.Step(Scenario.Frame);

        Assert.IsNull(recorder.Finish().Frames[0].WorldHash);
    }

    [TestMethod]
    public void A_Game_that_has_already_run_a_Frame_cannot_be_recorded()
    {
        using var game = TallyGame.Create(new GameOptions(), spawnInStartup: true);
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);
        layer.Step(Scenario.Frame);

        Assert.ThrowsExactly<InvalidOperationException>(() => new FrameRecorder(game));
    }

    [TestMethod]
    public void A_Game_is_recorded_by_one_recorder_at_a_time_and_a_disposed_recorder_stops()
    {
        using var game = TallyGame.Create(new GameOptions(), spawnInStartup: true);
        var recorder = new FrameRecorder(game);

        Assert.ThrowsExactly<InvalidOperationException>(() => new FrameRecorder(game));
        recorder.Dispose();
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);
        layer.Step(Scenario.Frame);

        Assert.AreEqual(0, recorder.FrameCount, "a detached recorder sees nothing");
    }

    [TestMethod]
    public void Another_World_that_holds_Entities_is_refused_because_the_start_Snapshot_holds_one_World()
    {
        using var game = TallyGame.Create(new GameOptions(), spawnInStartup: true);
        var other = game.AddWorld([]);
        other.Create();

        Assert.ThrowsExactly<NotSupportedException>(() => new FrameRecorder(game));
    }
}
#endif
