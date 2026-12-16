using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Ecs;
using DotNetGE.Graphics.Cases;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.Null;

namespace DotNetGE.Gui.Renderer.Cases;

/// <summary>One quad as the shader reads it, read back from what the renderer wrote to the quad buffer.</summary>
internal readonly record struct WrittenQuad(Vector4 Rect, Vector4 Uv, Vector4 Color, uint Mode);

/// <summary>A GUI renderer on the null Backend with a target to draw into, and the means to record a frame and read back its command stream (ADR 0021).</summary>
internal sealed class Stage
{
    public const uint TargetWidth = 200;
    public const uint TargetHeight = 100;

    private Stage(SpriteRig rig, GuiRenderer renderer, GuiRenderTarget target)
    {
        Rig = rig;
        Renderer = renderer;
        Target = target;
    }

    public SpriteRig Rig { get; }

    public GuiRenderer Renderer { get; }

    public GuiRenderTarget Target { get; }

    public Device Device => Rig.Device;

    /// <summary>A renderer over the rig's Device and a target to draw into. The frame the atlas and the renderer were made in is ended, so the first <see cref="Draw"/> shows only its own work.</summary>
    public static Stage Create(SpriteRig rig, GuiFonts? fonts = null, int glyphBudget = 1 << 18)
    {
        // The null Backend consumes WGSL (the Command Stream carries it as given); what the shader does is the image Cases' business.
        var renderer = new GuiRenderer(rig.Device, GuiShader.Module(), TextureFormat.Rgba8UnormSrgb, fonts ?? new GuiFonts(), glyphBudget);
        var texture = rig.Device.CreateTexture(new TextureDescriptor(TargetWidth, TargetHeight, TextureFormat.Rgba8UnormSrgb, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: "target"));
        rig.Device.EndFrame();
        return new Stage(rig, renderer, new GuiRenderTarget(texture, TargetWidth, TargetHeight));
    }

    /// <summary>Records one frame of the commands, submits it and ends the frame; returns what the null Backend recorded and what the renderer reports.</summary>
    public (RecordedFrame Frame, GuiRenderStats Stats) Draw(IReadOnlyList<GuiDrawCommand> commands, World world, Color? clear = null)
    {
        var encoder = Device.CreateCommandEncoder("test");
        var stats = Renderer.Record(encoder, Target, commands.ToArray(), world, Rig.Assets, clear);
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

    /// <summary>The quads a frame wrote to the quad buffer: the one write that is not the 16-byte view uniform.</summary>
    public static IReadOnlyList<WrittenQuad> Quads(RecordedFrame frame)
    {
        var writes = frame.Of(Opcode.WriteBuffer).Where(w => w.Bytes("data").Length != 16).ToArray();
        if (writes.Length == 0)
        {
            return [];
        }

        var floats = MemoryMarshal.Cast<byte, float>(writes.Single().Bytes("data"));
        var quads = new List<WrittenQuad>();
        for (var i = 0; i + 16 <= floats.Length; i += 16)
        {
            var mode = BitConverter.SingleToUInt32Bits(floats[i + 12]);
            quads.Add(new WrittenQuad(
                new Vector4(floats[i], floats[i + 1], floats[i + 2], floats[i + 3]),
                new Vector4(floats[i + 4], floats[i + 5], floats[i + 6], floats[i + 7]),
                new Vector4(floats[i + 8], floats[i + 9], floats[i + 10], floats[i + 11]),
                mode));
        }

        return quads;
    }

    /// <summary>How many records with an opcode every frame the Backend ended holds.</summary>
    public int CountEver(Opcode opcode) => Rig.Backend.Frames.Sum(f => f.Of(opcode).Count);

    private void AssertNoDiagnostics()
    {
        var diagnostics = Device.TakeDiagnostics();
        DotNetGE.Testing.Cases.Assert.True(diagnostics.Count == 0, "the RHI reported: " + string.Join("; ", diagnostics));
    }
}
