using System;
using System.Collections.Generic;
using System.IO;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Recordings;

namespace DotNetGE.Platform.Headless;

/// <summary>
/// Replays a <see cref="Recording"/> on the headless layer over its virtual clock (ADR 0020): a new Game is created from the Recording's start state,
/// every recorded Frame Request and Input Batch is played into it unchanged, and after each Frame the Platform Commands the Game issued and its
/// <see cref="WorldHash"/> are compared with the ones recorded. Replaying needs no recorder, so it works in every configuration and on every host.
/// </summary>
[UnstableApi]
public static class RecordingReplayer
{
    /// <summary>
    /// Replays <paramref name="recording"/> into a Game made by <paramref name="createGame"/> and stops at the first Frame whose recorded Platform Commands
    /// or World-hash checkpoint differ from what the replay produced. The Game is disposed before this returns.
    /// </summary>
    /// <param name="recording">What to replay.</param>
    /// <param name="createGame">Creates the Game to replay into from the options the Recording started with (its Fixed Update rate and cap). The Game must be the build the Recording was made with.</param>
    /// <param name="components">The Component descriptors a start Snapshot may hold (for generated Components, <c>GeneratedComponents.All</c>); required when the Recording starts from a Snapshot.</param>
    /// <exception cref="ArgumentException">The Recording starts from a Snapshot and <paramref name="components"/> is null.</exception>
    /// <exception cref="InvalidDataException">The start Snapshot is damaged or does not fit this build's Components.</exception>
    public static ReplayResult Replay(Recording recording, Func<GameOptions, Game> createGame, IEnumerable<ComponentDescriptor>? components = null)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(createGame);
        if (recording.Start.HasSnapshot && components is null)
        {
            throw new ArgumentException("The Recording starts from a Snapshot, so the Component descriptors it may hold are needed.", nameof(components));
        }

        using var game = createGame(recording.Start.CreateOptions()) ?? throw new InvalidOperationException("createGame returned no Game.");
        if (recording.Start.HasSnapshot)
        {
            game.RestoreWorld(Snapshot.FromBytes(recording.Start.Snapshot.Span), components!);
        }

        var layer = new HeadlessPlatformLayer();
        layer.Run(game);

        var checkpoints = 0;
        var commandSets = 0;
        for (var index = 0; index < recording.Frames.Count; index++)
        {
            var frame = recording.Frames[index];
            var first = layer.Commands.Count;
            layer.Play(frame);

            if (frame.ExpectedCommands is { } expected)
            {
                commandSets++;
                var difference = Compare(expected, layer.Commands, first);
                if (difference is not null)
                {
                    return new ReplayResult(index + 1, checkpoints, commandSets, new ReplayMismatch(index, ReplayMismatchKind.Commands, difference, null, null));
                }
            }

            if (frame.WorldHash is { } hash)
            {
                checkpoints++;
                var actual = WorldHash.Of(game);
                if (actual != hash)
                {
                    return new ReplayResult(index + 1, checkpoints, commandSets, new ReplayMismatch(index, ReplayMismatchKind.WorldHash, $"the World hash is {actual:X16}, the Recording has {hash:X16}", hash, actual));
                }
            }
        }

        return new ReplayResult(recording.Frames.Count, checkpoints, commandSets, null);
    }

    private static string? Compare(IReadOnlyList<PlatformCommand> expected, IReadOnlyList<PlatformCommand> issued, int first)
    {
        var count = issued.Count - first;
        if (count != expected.Count)
        {
            return $"the Game issued {count} Platform Commands, the Recording has {expected.Count}";
        }

        for (var i = 0; i < count; i++)
        {
            var want = expected[i];
            var got = issued[first + i];
            if (want.Kind != got.Kind || want.Text != got.Text || want.Area != got.Area || want.Id != got.Id || !want.Data.Span.SequenceEqual(got.Data.Span))
            {
                return $"Platform Command {i} is {got.Kind} '{got.Text}' (id {got.Id}, {got.Data.Length} bytes), the Recording has {want.Kind} '{want.Text}' (id {want.Id}, {want.Data.Length} bytes)";
            }
        }

        return null;
    }
}

/// <summary>What a <see cref="RecordingReplayer"/> run found.</summary>
[UnstableApi]
public sealed class ReplayResult
{
    internal ReplayResult(int framesReplayed, int checkpointsVerified, int commandSetsVerified, ReplayMismatch? mismatch)
    {
        FramesReplayed = framesReplayed;
        CheckpointsVerified = checkpointsVerified;
        CommandSetsVerified = commandSetsVerified;
        Mismatch = mismatch;
    }

    /// <summary>True when every checkpoint and every recorded set of Platform Commands matched.</summary>
    public bool Succeeded => Mismatch is null;

    /// <summary>How many Frames were played, including the one that mismatched.</summary>
    public int FramesReplayed { get; }

    /// <summary>How many World-hash checkpoints were compared, including a mismatching one.</summary>
    public int CheckpointsVerified { get; }

    /// <summary>How many Frames' recorded Platform Commands were compared, including a mismatching one.</summary>
    public int CommandSetsVerified { get; }

    /// <summary>The first difference found, or null; the replay stops there, because a Game that has diverged says nothing about the Frames after it.</summary>
    public ReplayMismatch? Mismatch { get; }
}

/// <summary>The first Frame of a replay that did not match its Recording.</summary>
[UnstableApi]
public sealed class ReplayMismatch
{
    internal ReplayMismatch(int frameIndex, ReplayMismatchKind kind, string detail, ulong? expectedHash, ulong? actualHash)
    {
        FrameIndex = frameIndex;
        Kind = kind;
        Detail = detail;
        ExpectedHash = expectedHash;
        ActualHash = actualHash;
    }

    /// <summary>The zero-based index of the Frame in the Recording.</summary>
    public int FrameIndex { get; }

    /// <summary>What differed.</summary>
    public ReplayMismatchKind Kind { get; }

    /// <summary>A sentence saying how it differed.</summary>
    public string Detail { get; }

    /// <summary>The recorded World hash of a <see cref="ReplayMismatchKind.WorldHash"/> mismatch, otherwise null.</summary>
    public ulong? ExpectedHash { get; }

    /// <summary>The World hash the replay reached for a <see cref="ReplayMismatchKind.WorldHash"/> mismatch, otherwise null.</summary>
    public ulong? ActualHash { get; }
}

/// <summary>What a replay compares after each Frame. Append-only.</summary>
[UnstableApi]
public enum ReplayMismatchKind
{
    /// <summary>The Platform Commands the Game issued differ from the recorded ones.</summary>
    Commands = 0,

    /// <summary>The World hash differs from the recorded checkpoint.</summary>
    WorldHash = 1,
}
