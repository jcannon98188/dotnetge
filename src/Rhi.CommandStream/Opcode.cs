namespace DotNetGE.Rhi.CommandStream;

/// <summary>
/// The Command Stream opcodes (ADR 0021). Values are the 16-bit opcode of a record header, are never reused and never renumbered:
/// the stream is as unstable as the Backend SPI, but within one Interface Version a number means one thing.
/// </summary>
public enum Opcode : ushort
{
    // Queue-level calls: resource creation and destruction and Queue writes, recorded in call order.
    CreateBuffer = 1,
    DestroyBuffer = 2,
    CreateTexture = 3,
    DestroyTexture = 4,
    CreateSampler = 5,
    DestroySampler = 6,
    CreateShaderModule = 7,
    DestroyShaderModule = 8,
    CreateBindGroupLayout = 9,
    DestroyBindGroupLayout = 10,
    CreatePipelineLayout = 11,
    DestroyPipelineLayout = 12,
    CreateBindGroup = 13,
    DestroyBindGroup = 14,
    CreateRenderPipeline = 15,
    DestroyRenderPipeline = 16,
    CreateComputePipeline = 17,
    DestroyComputePipeline = 18,
    WriteBuffer = 19,
    WriteTexture = 20,

    // Readback requests (ADR 0021): queue-level, recorded after the Frame's encoders so the read sees their results. The answer is a Completion Record.
    ReadBuffer = 21,
    ReadTexture = 22,

    // A large write whose bytes sit in the Frame's upload arena, and the record that ends a Frame stream.
    WriteBufferArena = 23,
    EndFrame = 24,

    // Presentation to a browser canvas: the surface configuration and the Frame's backbuffer handle.
    ConfigureSurface = 25,
    BindBackbuffer = 26,

    // Command Encoder calls: one segment per encoder.
    BeginRenderPass = 32,
    EndRenderPass = 33,
    BeginComputePass = 34,
    EndComputePass = 35,
    SetPipeline = 36,
    SetBindGroup = 37,
    SetVertexBuffer = 38,
    SetIndexBuffer = 39,
    Draw = 40,
    DrawIndexed = 41,
    Dispatch = 42,
    CopyBufferToBuffer = 43,
}
