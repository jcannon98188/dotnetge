using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Recordings.Cases;

/// <summary>Recordings of a Game whose state is a Resource and Events (ADR 0034): their World-hash checkpoints cover both, and a Snapshot start carries both.</summary>
public static class StoreRecordingCases
{
    private static ReplayResult Replay(Recording recording, IReadOnlyList<SystemDescriptor>? systems = null) =>
        RecordingReplayer.Replay(recording, options => StoreGame.Create(options, systems: systems), GeneratedComponents.All);

    private static Capture Record(bool preset) =>
        new((options, notice) => StoreGame.Create(options, notice, preset: preset), options: null, startFromSnapshot: preset);

    [Case]
    public static void A_Recording_of_Systems_that_send_Events_and_write_a_Resource_replays_with_matching_checkpoints()
    {
        using var capture = Record(preset: false);
        var recording = capture.RunScenario();

        Assert.Equal(3, capture.Game.World.GetResource<PressCount>().Presses, "the scenario presses three keys");
        Assert.True(recording.Frames.Select(f => f.WorldHash).Distinct().Count() > 3, "the Resource and the Events in flight change the hash from Frame to Frame");
        var result = Replay(recording);

        Assert.True(result.Succeeded, result.Mismatch?.Detail);
        Assert.Equal(Scenario.Frames, result.CheckpointsVerified);
    }

    [Case]
    public static void A_replay_that_leaves_out_a_sending_System_fails_at_the_checkpoint_of_the_first_key_press()
    {
        using var capture = Record(preset: false);
        var recording = capture.RunScenario();

        var onlyCount = GeneratedSystems.All.Where(s => s.Name.EndsWith(".Count", StringComparison.Ordinal)).ToArray();
        var result = Replay(recording, onlyCount);

        Assert.False(result.Succeeded, "without the Notice System the Resource and the Events differ, so the World hash must");
        Assert.True(result.Mismatch is not null, "the replay reports where it diverged");
    }

    [Case]
    public static void A_Recording_that_starts_from_a_Snapshot_restores_the_Resource_and_the_Events_in_flight()
    {
        using var capture = Record(preset: true);
        var recording = capture.RunScenario();

        Assert.True(recording.Start.HasSnapshot, "the World holds a Resource and an Event, so the Recording starts from a Snapshot");
        Assert.Equal(14, capture.Game.World.GetResource<PressCount>().Presses, "ten from the start, the Event in flight and three key presses");
        var result = Replay(recording);

        Assert.True(result.Succeeded, result.Mismatch?.Detail);
        Assert.Equal(Scenario.Frames, result.CheckpointsVerified);
    }
}
