using System;

namespace DotNetGE.Rhi.WebGpu;

/// <summary>
/// Where the browser Backend sends its packed Frame streams (ADR 0021): the JS executor that replays them on the WebGPU device. The browser implementation
/// is <see cref="BrowserExecutor"/>; tests and out-of-tree hosts supply their own.
/// </summary>
[UnstableApi]
public interface IGpuExecutor
{
    /// <summary>Replays <paramref name="stream"/> in order. <paramref name="arena"/> is the upload arena the stream's <c>WriteBufferArena</c> records point into. Both are valid for this call only.</summary>
    void Execute(ReadOnlySpan<byte> stream, ReadOnlySpan<byte> arena);

    /// <summary>
    /// Copies the Completion Records that arrived since the last call into <paramref name="destination"/> (whole records only) and returns how many bytes it wrote.
    /// When the next record does not fit, nothing is copied and the result is the negative of the size it needs.
    /// </summary>
    int Drain(Span<byte> destination);

    /// <summary>
    /// Blocks until every asynchronous operation the executor has started (pipeline creation, readback, queue completion) has resolved, so the next
    /// <see cref="Drain"/> sees all their records. False when the host cannot block (the same-thread and worker placements of a real Game): callers then poll across Frames.
    /// </summary>
    bool TryWaitIdle();

    /// <summary>
    /// The optional Features (by their WebGPU names, for example <c>texture-compression-bc</c>) the executor's device was created with, which the Backend advertises beside those its options name (ADR 0037).
    /// Empty when the executor cannot tell, which is every executor that predates this member.
    /// </summary>
    System.Collections.Generic.IReadOnlyList<string> Features => [];
}
