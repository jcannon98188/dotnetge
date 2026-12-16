using System;
using System.Threading;

namespace DotNetGE.Rhi;

/// <summary>
/// The asynchronous answer to a <see cref="Queue.ReadBuffer"/> or <see cref="Queue.ReadTexture"/> (ADR 0008, ADR 0021): the bytes arrive some
/// Frames after the request, never at the call. A readback observes every write and every submitted encoder of the Frame it was issued in, and
/// is answered when the GPU has finished that Frame, which a Backend learns while <see cref="Device.EndFrame"/> runs. A caller keeps the
/// object and polls <see cref="IsComplete"/>; nothing ever blocks the Game thread.
/// </summary>
public sealed class Readback
{
    private const int Pending = 0;
    private const int Done = 1;
    private const int Failed = 2;

    private byte[]? _data;
    private int _state;

    internal Readback(int size)
    {
        Size = size;
    }

    /// <summary>How many bytes the answer holds.</summary>
    public int Size { get; }

    /// <summary>True once the bytes have arrived.</summary>
    public bool IsComplete => Volatile.Read(ref _state) == Done;

    /// <summary>True when the request was rejected by the validation layer or the Backend lost the work; it will never complete.</summary>
    public bool IsFailed => Volatile.Read(ref _state) == Failed;

    /// <summary>The bytes. For a texture, rows are tightly packed (no row padding) in row-major order.</summary>
    /// <exception cref="InvalidOperationException">The readback is not complete yet, or failed.</exception>
    public ReadOnlyMemory<byte> Data => IsComplete ? _data! : throw new InvalidOperationException(IsFailed
        ? "The readback failed and has no data."
        : "The readback is not complete: keep ending Frames until IsComplete is true.");

    /// <summary>Called by a Backend when the GPU has produced the bytes. The length must be <see cref="Size"/>.</summary>
    [UnstableApi]
    public void Complete(ReadOnlySpan<byte> data)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(data.Length, Size, nameof(data));
        _data = data.ToArray();
        Interlocked.CompareExchange(ref _state, Done, Pending);
    }

    /// <summary>Called by a Backend that can no longer produce the bytes.</summary>
    [UnstableApi]
    public void Fail() => Interlocked.CompareExchange(ref _state, Failed, Pending);

    internal static Readback Rejected(int size)
    {
        var readback = new Readback(size);
        readback.Fail();
        return readback;
    }
}

/// <summary>
/// The GPU device was lost: a driver reset, a removed adapter or a crashed context. Device loss is fatal by design (ADR 0008, ADR 0033): every
/// resource the Game made lived on the lost device, so the only recovery is a fresh start, and the Game's error handler reports this exception.
/// </summary>
public sealed class DeviceLostException : Exception
{
    /// <summary>Creates the exception.</summary>
    public DeviceLostException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with the failure that revealed the loss.</summary>
    public DeviceLostException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
