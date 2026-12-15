using System;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Recordings.Cases;

/// <summary>Replay of a Recording on the headless layer over the virtual clock (ADR 0020): the Game is rebuilt from the start state and fed the recorded Frames.</summary>
public static class ReplayCases
{
    /// <summary>Replays into a fresh Tally Game: the Entity is spawned in Startup unless the Recording starts from a Snapshot that already holds it.</summary>
    public static ReplayResult Replay(Recording recording, Action<GameOptions>? change = null) =>
        RecordingReplayer.Replay(
            recording,
            options =>
            {
                change?.Invoke(options);
                return TallyGame.Create(options, spawnInStartup: !recording.Start.HasSnapshot);
            },
            GeneratedComponents.All);

    [Case]
    public static void A_recorded_headless_session_replays_with_matching_World_hash_checkpoints()
    {
        using var capture = new Capture(spawnInStartup: true);
        var recording = capture.RunScenario();

        Assert.Equal(Scenario.Frames, recording.Frames.Count);
        Assert.True(recording.Frames.All(f => f.WorldHash is not null && f.ExpectedCommands is not null), "every Frame carries a checkpoint and its commands");
        var result = Replay(recording);

        Assert.True(result.Succeeded, result.Mismatch?.Detail);
        Assert.Equal(Scenario.Frames, result.FramesReplayed);
        Assert.Equal(Scenario.Frames, result.CheckpointsVerified);
        Assert.Equal(Scenario.Frames, result.CommandSetsVerified);
    }

    [Case]
    public static void The_scenario_exercises_input_commands_storage_and_the_lifecycle()
    {
        using var capture = new Capture(spawnInStartup: true);
        var recording = capture.RunScenario();

        var kinds = recording.Frames.SelectMany(f => f.Events.ToArray()).Select(e => e.Kind).ToHashSet();
        Assert.True(kinds.Contains(InputEventKind.KeyDown) && kinds.Contains(InputEventKind.Text) && kinds.Contains(InputEventKind.KeyUp), "input events are recorded");
        Assert.True(kinds.Contains(InputEventKind.StorageWriteCompleted) && kinds.Contains(InputEventKind.Resumed), "the layer's own events are recorded as the Game saw them");
        var commands = recording.Frames.SelectMany(f => f.ExpectedCommands!).Select(c => c.Kind).ToHashSet();
        Assert.True(commands.Contains(PlatformCommandKind.SetWindowTitle) && commands.Contains(PlatformCommandKind.StorageWrite) && commands.Contains(PlatformCommandKind.Quit), "the commands are recorded");
        Assert.True(recording.Frames.Any(f => f.Request.Lifecycle == LifecycleState.Suspending), "the final Suspending Frame is recorded");
        Assert.True(recording.Frames.Select(f => f.Request.Surface.Generation).Distinct().Count() > 1, "the Surface change is recorded");

        var tally = TallyGame.Read(capture.Game);
        Assert.Equal(3, tally.Presses);
        Assert.Equal(2, tally.Characters);
        Assert.Equal(1, tally.Resumes);
        Assert.True(tally.StorageCompletions > 0, "the Game saw its Storage completions");
    }

    [Case]
    public static void A_Recording_survives_its_bytes_and_still_replays()
    {
        using var capture = new Capture(spawnInStartup: true);
        var recording = capture.RunScenario();

        var bytes = recording.ToBytes();
        var read = Recording.FromBytes(bytes);

        Assert.SequenceEqual(bytes, read.ToBytes(), "writing what was read gives the same bytes");
        Assert.Equal(recording.Frames.Count, read.Frames.Count);
        Assert.True(Replay(read).Succeeded, "the read Recording replays");
    }

    [Case]
    public static void A_Recording_that_starts_from_a_Snapshot_replays_from_that_state()
    {
        using var capture = new Capture(spawnInStartup: false);
        var recording = capture.RunScenario();

        Assert.True(recording.Start.HasSnapshot, "the Game already held an Entity when recording began");
        Assert.True(Replay(recording).Succeeded, "the replay restores the Snapshot and matches every checkpoint");
    }

    [Case]
    public static void A_Snapshot_start_needs_the_Component_descriptors()
    {
        using var capture = new Capture(spawnInStartup: false);
        var recording = capture.RunScenario();

        Assert.Throws<ArgumentException>(() => RecordingReplayer.Replay(recording, options => TallyGame.Create(options, spawnInStartup: false)));
    }

    [Case]
    public static void A_Game_that_behaves_differently_fails_at_a_World_hash_checkpoint()
    {
        using var capture = new Capture(spawnInStartup: true);
        var recording = capture.RunScenario();

        // A different Fixed Update rate changes how many Fixed Updates each Frame runs, and so the Tally's tick count.
        var result = Replay(recording, options => options.FixedUpdatesPerSecond = 30);

        Assert.False(result.Succeeded, "a different Game must not replay cleanly");
        Assert.Equal(ReplayMismatchKind.WorldHash, result.Mismatch!.Kind);
        Assert.NotEqual(result.Mismatch.ExpectedHash, result.Mismatch.ActualHash);
        Assert.Equal(result.Mismatch.FrameIndex + 1, result.FramesReplayed, "the replay stops at the first difference");
    }

    [Case]
    public static void A_damaged_checkpoint_is_reported_at_its_Frame()
    {
        using var capture = new Capture(spawnInStartup: true);
        var recording = capture.RunScenario();
        var damaged = Rebuild(recording, (index, frame) => index == 10
            ? new RecordedFrame(frame.Request, frame.Events, frame.TextArena, frame.DataArena, frame.ExpectedCommands, frame.WorldHash ^ 1UL)
            : frame);

        var result = Replay(damaged);

        Assert.False(result.Succeeded, "the changed checkpoint must not match");
        Assert.Equal(10, result.Mismatch!.FrameIndex);
        Assert.Equal(ReplayMismatchKind.WorldHash, result.Mismatch.Kind);
        Assert.Equal(recording.Frames[10].WorldHash!.Value ^ 1UL, result.Mismatch.ExpectedHash!.Value);
        Assert.Equal(recording.Frames[10].WorldHash!.Value, result.Mismatch.ActualHash!.Value);
        Assert.Equal(11, result.FramesReplayed);
        Assert.Equal(11, result.CheckpointsVerified);
    }

    [Case]
    public static void A_Platform_Command_that_differs_from_the_recorded_one_is_reported()
    {
        using var capture = new Capture(spawnInStartup: true);
        var recording = capture.RunScenario();
        var title = Array.FindIndex(recording.Frames.ToArray(), f => f.ExpectedCommands!.Any(c => c.Kind == PlatformCommandKind.SetWindowTitle));
        Assert.True(title >= 0, "the session sets a window title");
        var changed = Rebuild(recording, (index, frame) => index != title
            ? frame
            : new RecordedFrame(
                frame.Request,
                frame.Events,
                frame.TextArena,
                frame.DataArena,
                frame.ExpectedCommands!.Select(c => c.Kind == PlatformCommandKind.SetWindowTitle ? new PlatformCommand(c.Kind, "something else") : c).ToArray(),
                frame.WorldHash));

        var result = Replay(changed);

        Assert.False(result.Succeeded, "a different command must not match");
        Assert.Equal(title, result.Mismatch!.FrameIndex);
        Assert.Equal(ReplayMismatchKind.Commands, result.Mismatch.Kind);
    }

    [Case]
    public static void A_Recording_without_checkpoints_or_commands_replays_without_comparing()
    {
        using var capture = new Capture(spawnInStartup: true);
        var recording = capture.RunScenario();
        var bare = Rebuild(recording, (_, frame) => new RecordedFrame(frame.Request, frame.Events, frame.TextArena, frame.DataArena));

        var result = Replay(bare);

        Assert.True(result.Succeeded, "nothing to compare, nothing to differ");
        Assert.Equal(Scenario.Frames, result.FramesReplayed);
        Assert.Equal(0, result.CheckpointsVerified);
        Assert.Equal(0, result.CommandSetsVerified);
    }

    private static Recording Rebuild(Recording recording, Func<int, RecordedFrame, RecordedFrame> change) =>
        new(recording.Start, recording.Frames.Select((frame, index) => change(index, frame)).ToArray(), recording.SkippedRecords);
}
