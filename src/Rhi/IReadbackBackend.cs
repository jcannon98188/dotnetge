using System;

namespace DotNetGE.Rhi;

/// <summary>
/// An optional Backend capability: copying GPU memory back to the CPU, synchronously. The RHI has no readback in its Stable surface (a game never
/// stalls on the GPU), so this exists for result Cases of the Backend Conformance Suite and for tools: a Backend whose
/// <see cref="BackendCapabilities.ExecutesGpuWork"/> is true implements it.
/// </summary>
/// <remarks>Readback sees the work of Frames that have ended: submit, <see cref="Device.EndFrame"/>, then read.</remarks>
[UnstableApi]
public interface IReadbackBackend
{
    /// <summary>Reads <paramref name="size"/> bytes of a buffer that has <see cref="BufferUsage.CopySrc"/>, starting at <paramref name="offset"/>.</summary>
    byte[] ReadBuffer(BufferHandle buffer, ulong offset, ulong size);

    /// <summary>Reads mip level 0 of a 2D texture that has <see cref="TextureUsage.CopySrc"/> as tightly packed rows.</summary>
    byte[] ReadTexture(TextureHandle texture);
}
