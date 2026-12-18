using System.Collections.Generic;
using System.Linq;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.Null;

namespace DotNetGE.Renderer3D.Cases;

/// <summary>A renderer on the null Backend with a target to draw into, and the means to record a frame and read back its command stream (ADR 0021).</summary>
internal sealed class Stage
{
    public const uint TargetWidth = 200;
    public const uint TargetHeight = 100;
    public const uint ShadowMapSize = 64;

    private readonly Dictionary<Opcode, int> _baseline = new();

    private Stage(BakedModels models, MeshRenderer renderer, TransientTexturePool pool, MeshRenderTarget target)
    {
        Models = models;
        Renderer = renderer;
        Pool = pool;
        Target = target;
    }

    public BakedModels Models { get; }

    public MeshRenderer Renderer { get; }

    public TransientTexturePool Pool { get; }

    public MeshRenderTarget Target { get; }

    public Device Device => Models.Device;

    /// <summary>A renderer over the models' Device and a target to draw into. The frame the models and the renderer were made in is ended, so the first <see cref="Draw"/> shows only its own work.</summary>
    public static Stage Create(BakedModels models, bool skinned = false)
    {
        models.Device.EndFrame();
        var baseline = new Dictionary<Opcode, int>();
        foreach (var opcode in new[] { Opcode.CreateBuffer, Opcode.DestroyBuffer, Opcode.CreateTexture, Opcode.DestroyTexture, Opcode.CreateSampler, Opcode.DestroySampler, Opcode.CreateBindGroup, Opcode.DestroyBindGroup, Opcode.CreateBindGroupLayout, Opcode.DestroyBindGroupLayout, Opcode.CreatePipelineLayout, Opcode.DestroyPipelineLayout, Opcode.CreateShaderModule, Opcode.DestroyShaderModule, Opcode.CreateRenderPipeline, Opcode.DestroyRenderPipeline })
        {
            baseline[opcode] = models.Backend!.Frames.Sum(f => f.Of(opcode).Count);
        }

        // The null Backend consumes WGSL (the Command Stream carries it as given); what the shaders do is the image Cases' business.
        var pool = new TransientTexturePool(models.Device);
        var renderer = skinned
            ? new MeshRenderer(models.Device, PbrShader.Module(), ShadowShader.Module(), ToneMapShader.Module(), TextureFormat.Rgba8UnormSrgb, pool, ShadowMapSize, PbrShader.SkinnedModule(), ShadowShader.SkinnedModule())
            : new MeshRenderer(models.Device, PbrShader.Module(), ShadowShader.Module(), ToneMapShader.Module(), TextureFormat.Rgba8UnormSrgb, pool, ShadowMapSize);
        var texture = models.Device.CreateTexture(new TextureDescriptor(TargetWidth, TargetHeight, TextureFormat.Rgba8UnormSrgb, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: "target"));
        models.Device.EndFrame();
        var stage = new Stage(models, renderer, pool, new MeshRenderTarget(texture, TargetWidth, TargetHeight));
        foreach (var (opcode, count) in baseline)
        {
            stage._baseline[opcode] = count;
        }

        return stage;
    }

    /// <summary>Records one frame of the given cameras, meshes and lights, submits it and ends the frame; returns what the null Backend recorded and what the renderer reports.</summary>
    public (RecordedFrame Frame, MeshRenderStats Stats) Draw(IReadOnlyList<MeshCameraInput> cameras, IReadOnlyList<MeshCandidate> meshes, IReadOnlyList<MeshLight>? lights = null)
    {
        var encoder = Device.CreateCommandEncoder("test");
        var stats = Renderer.Record(encoder, Target, cameras.ToArray(), meshes.ToArray(), (lights ?? []).ToArray());
        encoder.Finish();
        Device.Queue.Submit(encoder);
        Device.EndFrame();
        AssertNoDiagnostics();
        return (Models.Backend!.LastFrame, stats);
    }

    /// <summary>Ends frames with no work until everything destroyed has really gone, which takes the frames in flight and one more.</summary>
    public void Drain()
    {
        for (var i = 0; i <= Device.FramesInFlight; i++)
        {
            Device.EndFrame();
        }
    }

    /// <summary>The commands the encoders recorded: everything from the first render pass on.</summary>
    public static IReadOnlyList<DecodedCommand> Encoded(RecordedFrame frame) =>
        frame.Commands.SkipWhile(c => c.Opcode != Opcode.BeginRenderPass).ToArray();

    /// <summary>How many records with an opcode every frame the Backend ended holds since the stage was made.</summary>
    public int CountSinceStart(Opcode opcode) => Models.Backend!.Frames.Sum(f => f.Of(opcode).Count) - _baseline[opcode];

    /// <summary>The record that made the render pipeline with this handle, from any frame the Backend ended.</summary>
    public DecodedCommand PipelineCreated(ulong pipeline) =>
        Models.Backend!.Frames.SelectMany(f => f.Of(Opcode.CreateRenderPipeline)).Single(c => c.U64("pipeline") == pipeline);

    /// <summary>True when the pipeline set by <paramref name="setPipeline"/> is the tone-mapping resolve: the one pipeline that draws into the presentation target's format, since the lit pipelines draw into the floating-point target.</summary>
    public bool IsResolve(DecodedCommand setPipeline) =>
        PipelineCreated(setPipeline.U64("pipeline")).U32Array("colorFormats").ToArray().SequenceEqual([(uint)TextureFormat.Rgba8UnormSrgb]);

    /// <summary>The pipelines a frame set to draw meshes and shadows, which is every pipeline but the tone-mapping resolve's.</summary>
    public IReadOnlyList<DecodedCommand> MeshPipelines(RecordedFrame frame) => frame.Of(Opcode.SetPipeline).Where(c => !IsResolve(c)).ToArray();

    /// <summary>The render passes of a frame that draw into the presentation target: each camera's tone-mapping resolve, or its clear when it had nothing to draw.</summary>
    public IReadOnlyList<DecodedCommand> TargetPasses(RecordedFrame frame) =>
        frame.Of(Opcode.BeginRenderPass).Where(p => p.U64Array("colorTextures").ToArray().SequenceEqual([Target.Texture.Value])).ToArray();

    /// <summary>The render passes of a frame that draw meshes into a floating-point target: one for each camera that had something to draw.</summary>
    public IReadOnlyList<DecodedCommand> HdrPasses(RecordedFrame frame) =>
        frame.Of(Opcode.BeginRenderPass).Where(p => p.U64Array("colorTextures").Length == 1 && p.U64Array("colorTextures")[0] != Target.Texture.Value).ToArray();

    private void AssertNoDiagnostics()
    {
        var diagnostics = Device.TakeDiagnostics();
        DotNetGE.Testing.Cases.Assert.True(diagnostics.Count == 0, "the RHI reported: " + string.Join("; ", diagnostics));
    }
}
