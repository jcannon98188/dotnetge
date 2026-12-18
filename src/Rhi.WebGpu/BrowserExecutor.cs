using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace DotNetGE.Rhi.WebGpu;

/// <summary>
/// The browser's <see cref="IGpuExecutor"/>: three <c>[JSImport]</c> calls into the <c>dotnetge-webgpu</c> module (<c>js/gpu-host.mjs</c>), which hands
/// each Frame stream to the executor. One call per Frame is the whole point of the Command Stream (ADR 0021). The module decides where the executor runs: on the
/// same thread (it cannot block, so <see cref="TryWaitIdle"/> is false) or in a Worker joined by a shared buffer (it can).
/// </summary>
[UnstableApi]
[SupportedOSPlatform("browser")]
public sealed partial class BrowserExecutor : IGpuExecutor
{
    /// <summary>Starts a fresh executor on the JS side: every Backend begins with empty handle tables, so a Backend made after another (as the conformance Cases do) never sees its resources.</summary>
    public BrowserExecutor() => Reset();

    /// <inheritdoc />
    public void Execute(ReadOnlySpan<byte> stream, ReadOnlySpan<byte> arena) => ExecuteFrame(AsMutable(stream), AsMutable(arena));

    /// <inheritdoc />
    public int Drain(Span<byte> destination) => DrainCompletions(destination);

    /// <inheritdoc />
    public bool TryWaitIdle() => WaitIdle();

    /// <inheritdoc />
    public System.Collections.Generic.IReadOnlyList<string> Features => DeviceFeatures().Split(',', StringSplitOptions.RemoveEmptyEntries);

    // The JS interop marshals only mutable spans as memory views; the JS side treats these two as read-only.
    private static Span<byte> AsMutable(ReadOnlySpan<byte> bytes) => MemoryMarshal.CreateSpan(ref Unsafe.AsRef(in MemoryMarshal.GetReference(bytes)), bytes.Length);

    [JSImport("reset", "dotnetge-webgpu")]
    private static partial void Reset();

    [JSImport("execute", "dotnetge-webgpu")]
    private static partial void ExecuteFrame([JSMarshalAs<JSType.MemoryView>] Span<byte> stream, [JSMarshalAs<JSType.MemoryView>] Span<byte> arena);

    [JSImport("drain", "dotnetge-webgpu")]
    private static partial int DrainCompletions([JSMarshalAs<JSType.MemoryView>] Span<byte> destination);

    [JSImport("waitIdle", "dotnetge-webgpu")]
    private static partial bool WaitIdle();

    [JSImport("features", "dotnetge-webgpu")]
    private static partial string DeviceFeatures();
}
