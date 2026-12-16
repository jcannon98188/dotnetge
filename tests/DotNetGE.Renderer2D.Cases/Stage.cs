using System.Collections.Generic;
using System.Linq;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.Null;

namespace DotNetGE.Renderer2D.Cases;

/// <summary>A renderer on the null Backend with a target to draw into, and the means to record a frame and read back its command stream (ADR 0021).</summary>
internal sealed class Stage
{
    public const uint TargetWidth = 200;
    public const uint TargetHeight = 100;

    private Stage(SpriteRig rig, SpriteRenderer renderer, SpriteRenderTarget target)
    {
        Rig = rig;
        Renderer = renderer;
        Target = target;
    }

    public SpriteRig Rig { get; }

    public SpriteRenderer Renderer { get; }

    public SpriteRenderTarget Target { get; }

    public Device Device => Rig.Device;

    /// <summary>A renderer over the rig's Device and a target to draw into. The frame the atlas and the renderer were made in is ended, so the first <see cref="Draw"/> shows only its own work.</summary>
    public static Stage Create(SpriteRig rig)
    {
        // The null Backend consumes WGSL (the Command Stream carries it as given); what the shader does is the image Cases' business.
        var renderer = new SpriteRenderer(rig.Device, SpriteShader.Module(), TextureFormat.Rgba8UnormSrgb);
        var texture = rig.Device.CreateTexture(new TextureDescriptor(TargetWidth, TargetHeight, TextureFormat.Rgba8UnormSrgb, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: "target"));
        rig.Device.EndFrame();
        return new Stage(rig, renderer, new SpriteRenderTarget(texture, TargetWidth, TargetHeight));
    }

    /// <summary>Records one frame of the given cameras and sprites, submits it and ends the frame; returns what the null Backend recorded and what the renderer reports.</summary>
    public (RecordedFrame Frame, SpriteRenderStats Stats) Draw(IReadOnlyList<SpriteCameraInput> cameras, IReadOnlyList<SpriteCandidate> sprites)
    {
        var encoder = Device.CreateCommandEncoder("test");
        var stats = Renderer.Record(encoder, Target, cameras.ToArray(), sprites.ToArray());
        encoder.Finish();
        Device.Queue.Submit(encoder);
        Device.EndFrame();
        AssertNoDiagnostics();
        return (Rig.Backend.LastFrame, stats);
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

    /// <summary>How many records with an opcode every frame the Backend ended holds.</summary>
    public int CountEver(Opcode opcode) => Rig.Backend.Frames.Sum(f => f.Of(opcode).Count);

    private void AssertNoDiagnostics()
    {
        var diagnostics = Device.TakeDiagnostics();
        DotNetGE.Testing.Cases.Assert.True(diagnostics.Count == 0, "the RHI reported: " + string.Join("; ", diagnostics));
    }
}
