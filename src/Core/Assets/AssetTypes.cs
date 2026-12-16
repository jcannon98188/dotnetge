using System;

namespace DotNetGE.Assets;

/// <summary>Where an Asset is in its life (ADR 0017).</summary>
[UnstableApi]
public enum AssetState
{
    /// <summary>Nobody holds the Asset, or a request for it has not been published by a pump yet.</summary>
    NotLoaded,

    /// <summary>Held, and being read, decoded or uploaded, or waiting for what it depends on.</summary>
    Loading,

    /// <summary>Loaded and usable.</summary>
    Ready,

    /// <summary>Loading failed. <see cref="AssetStatus.Failure"/> and <see cref="AssetStatus.Message"/> say why; unloading and loading again retries.</summary>
    Failed,
}

/// <summary>Why an Asset or a mount failed.</summary>
[UnstableApi]
public enum AssetFailure
{
    /// <summary>It did not fail.</summary>
    None,

    /// <summary>No mounted pack holds the Asset, or the manifest declares no such Set.</summary>
    Missing,

    /// <summary>No loader is registered for the Asset's kind.</summary>
    NoLoader,

    /// <summary>The Content Area could not read the Asset's bytes.</summary>
    ReadFailed,

    /// <summary>The loader threw while decoding, or the Asset is stored in a way this build cannot read.</summary>
    DecodeFailed,

    /// <summary>The loader threw while uploading.</summary>
    UploadFailed,

    /// <summary>An Asset this one needs failed.</summary>
    DependencyFailed,

    /// <summary>The packs are from a different build than the game expects, or than each other.</summary>
    BuildMismatch,

    /// <summary>The manifest or a pack index could not be read or understood, so nothing can be loaded.</summary>
    MountFailed,
}

/// <summary>The published state of an Asset, an Asset Set or the mount.</summary>
[UnstableApi]
public readonly struct AssetStatus : IEquatable<AssetStatus>
{
    private readonly string? _message;

    internal AssetStatus(AssetState state, AssetFailure failure, string message)
    {
        State = state;
        Failure = failure;
        _message = message;
    }

    /// <summary>The state.</summary>
    public AssetState State { get; }

    /// <summary>Why it failed, or <see cref="AssetFailure.None"/>.</summary>
    public AssetFailure Failure { get; }

    /// <summary>A sentence naming what failed, empty unless <see cref="State"/> is <see cref="AssetState.Failed"/>.</summary>
    public string Message => _message ?? string.Empty;

    /// <inheritdoc />
    public bool Equals(AssetStatus other) => State == other.State && Failure == other.Failure;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is AssetStatus other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(State, Failure);

    /// <inheritdoc />
    public override string ToString() => State == AssetState.Failed ? "Failed(" + Failure + "): " + Message : State.ToString();

    /// <summary>Equality.</summary>
    public static bool operator ==(AssetStatus left, AssetStatus right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(AssetStatus left, AssetStatus right) => !left.Equals(right);
}

/// <summary>An Asset changing state, published by a pump (ADR 0023: state changes and events appear at the start of a Frame).</summary>
[UnstableApi]
public readonly struct AssetEvent
{
    internal AssetEvent(AssetId id, AssetState state, AssetFailure failure, AssetReloadOutcome reload = AssetReloadOutcome.None)
    {
        Id = id;
        State = state;
        Failure = failure;
        Reload = reload;
    }

    /// <summary>The Asset.</summary>
    public AssetId Id { get; }

    /// <summary>The state it entered.</summary>
    public AssetState State { get; }

    /// <summary>The failure, when <see cref="State"/> is <see cref="AssetState.Failed"/>.</summary>
    public AssetFailure Failure { get; }

    /// <summary>
    /// Whether this event reports the dev launcher reloading the Asset (ADR 0004, ADR 0017) instead of a change of <see cref="State"/>: the Asset is Ready before and after, so the event names a
    /// new instance behind the same <see cref="AssetRef{T}"/>, or a reload that failed and left the previous one in place.
    /// </summary>
    public AssetReloadOutcome Reload { get; }
}

/// <summary>What a reload of an Asset came to, published once by the pump that finished it.</summary>
[UnstableApi]
public enum AssetReloadOutcome
{
    /// <summary>The event is not about a reload.</summary>
    None,

    /// <summary>The new data is in: the Asset is the same reference with a new instance behind it.</summary>
    Reloaded,

    /// <summary>The new data could not be read, decoded or uploaded; the previous instance is still in place and <see cref="AssetService.GetReloadFailure"/> says why.</summary>
    Failed,
}

/// <summary>
/// How much loading work one pump may do, so a Frame never spends its time decoding (ADR 0017). It counts bytes and operations rather than
/// time, so a run does the same work in the same pumps on every machine; an Asset larger than the byte budget still loads, alone, in a pump of its own.
/// </summary>
[UnstableApi]
public sealed class AssetBudget
{
    private long _maxDecodeBytesPerPump = 8L * 1024 * 1024;
    private int _maxUploadsPerPump = 16;

    /// <summary>The most bytes of Asset data one pump decodes (default 8 MiB), at least 1.</summary>
    public long MaxDecodeBytesPerPump
    {
        get => _maxDecodeBytesPerPump;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxDecodeBytesPerPump = value;
        }
    }

    /// <summary>The most Assets one pump uploads, such as to the GPU (default 16), at least 1.</summary>
    public int MaxUploadsPerPump
    {
        get => _maxUploadsPerPump;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxUploadsPerPump = value;
        }
    }
}
