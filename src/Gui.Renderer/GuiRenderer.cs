using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Rhi;
using DotNetGE.Text.Atlas;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Layout;

namespace DotNetGE.Gui.Renderer;

/// <summary>The texture a <see cref="GuiRenderer"/> draws into: a render attachment of the format the renderer was made for, and its size in pixels.</summary>
/// <param name="Texture">The texture.</param>
/// <param name="Width">Its width in pixels.</param>
/// <param name="Height">Its height in pixels.</param>
[UnstableApi]
public readonly record struct GuiRenderTarget(TextureHandle Texture, uint Width, uint Height);

/// <summary>What a <see cref="GuiRenderer"/> recorded for a frame.</summary>
/// <param name="Quads">The quads drawn: rectangles, image rectangles and glyphs.</param>
/// <param name="Batches">The batches drawn, one draw call and one texture bind each.</param>
/// <param name="MissingGlyphs">The glyphs of the frame's text that the Glyph Atlas had not generated within its per-frame budget; they are drawn by a later frame, and a caller that wants a complete image records again.</param>
[UnstableApi]
public readonly record struct GuiRenderStats(int Quads, int Batches, int MissingGlyphs);

/// <summary>
/// The GUI Renderer (ADR 0012): it draws a <see cref="GuiDrawCommand"/> list in screen space through the RHI, after the 2D and 3D Renderers have drawn the frame. The commands become quads in one storage
/// buffer, drawn in order with straight alpha blending and no depth; a Scroll Area's clip is applied to the quads' geometry (the RHI has no scissor), so a clipped quad is cut and its texture
/// coordinates cut with it. Text is laid out by the cached layout Service of the World's text store and drawn from a bitmap Glyph Atlas (ADR 0015) at the physical size of each command, so a glyph is
/// as sharp as the display allows; the atlas fills over the frames its budget needs and the renderer uploads the changed rows of its pages. Images are the frames of sprite atlases (ADR 0010),
/// stretched over the node's rectangle. The renderer owns its GPU objects and frees them in <see cref="Dispose"/>.
/// </summary>
[UnstableApi]
public sealed class GuiRenderer : IDisposable
{
    private const int ViewSize = 16;
    private const int UnusedFramesBeforeEviction = 120;
    private const int WhiteWidth = 64;
    private const int PageSize = 512;

    private readonly Device _device;
    private readonly GuiFonts _fonts;
    private readonly BindGroupLayoutHandle _frameLayout;
    private readonly BindGroupLayoutHandle _pageLayout;
    private readonly PipelineLayoutHandle _pipelineLayout;
    private readonly ShaderModuleHandle _shader;
    private readonly RenderPipelineHandle _pipeline;
    private readonly SamplerHandle _nearest;
    private readonly TextureHandle _white;
    private readonly BindGroupHandle _whiteGroup;
    private readonly BufferHandle _viewBuffer;
    private readonly GlyphAtlas _atlas;
    private readonly Dictionary<(SpriteAtlas Atlas, int Page), SpriteGroup> _spriteGroups = new();
    private readonly Dictionary<int, GlyphPage> _glyphPages = new();
    private readonly List<GuiQuad> _quads = [];
    private readonly List<Batch> _batches = [];
    private readonly List<GlyphQuad> _glyphQuads = [];
    private readonly byte[] _viewBytes = new byte[ViewSize];
    private TextLayoutService? _layouts;
    private TextStore? _layoutStore;
    private BufferHandle _quadBuffer;
    private BindGroupHandle _frameGroup;
    private int _quadCapacity;
    private long _frame;
    private bool _disposed;

    /// <summary>Makes a renderer that draws into targets of <paramref name="targetFormat"/>, with the module of <see cref="GuiShader"/> in whatever format this Device's Backend takes.</summary>
    /// <param name="device">The Device.</param>
    /// <param name="shader">The module of <see cref="GuiShader"/>.</param>
    /// <param name="targetFormat">The format of the targets.</param>
    /// <param name="fonts">The fonts text is drawn with.</param>
    /// <param name="glyphBudgetPixelsPerFrame">How many texels of glyph images the atlas generates in a frame; more glyphs wait for the next one.</param>
    public GuiRenderer(Device device, ShaderModuleDescriptor shader, TextureFormat targetFormat, GuiFonts fonts, int glyphBudgetPixelsPerFrame = 1 << 18)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(shader);
        ArgumentNullException.ThrowIfNull(fonts);
        _device = device;
        _fonts = fonts;
        TargetFormat = targetFormat;
        _frameLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Vertex, BindingKind.UniformBuffer, MinBindingSize: ViewSize),
            new BindGroupLayoutEntry(1, ShaderStage.Vertex, BindingKind.ReadOnlyStorageBuffer),
        ],
            "gui frame"));
        _pageLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.Sampler),
        ],
            "gui page"));
        _pipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([_frameLayout, _pageLayout], "gui"));
        _shader = device.CreateShaderModule(shader);
        _pipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(_pipelineLayout, new ProgrammableStage(_shader, GuiShader.VertexEntry))
        {
            Fragment = new ProgrammableStage(_shader, GuiShader.FragmentEntry),
            ColorFormats = [targetFormat],
            Blend = BlendMode.Alpha,
            Label = "gui",
        });
        _nearest = device.CreateSampler(new SamplerDescriptor
        {
            MagFilter = FilterMode.Nearest,
            MinFilter = FilterMode.Nearest,
            MipmapFilter = FilterMode.Nearest,
            AddressModeU = AddressMode.ClampToEdge,
            AddressModeV = AddressMode.ClampToEdge,
        });

        // The texture solid quads bind: a row of white 64 texels wide, so its row is the 256 bytes some Backends want a write's rows aligned to.
        _white = device.CreateTexture(new TextureDescriptor(WhiteWidth, 1, TextureFormat.Rgba8Unorm, TextureUsage.TextureBinding | TextureUsage.CopyDst, Label: "gui white"));
        var white = new byte[WhiteWidth * 4];
        Array.Fill(white, (byte)255);
        device.Queue.WriteTexture(_white, new TextureWriteRegion(0, 0, 0, WhiteWidth, 1, WhiteWidth * 4), white);
        _whiteGroup = MakeGroup(_white, _nearest, "gui white");
        _viewBuffer = device.CreateBuffer(new BufferDescriptor(ViewSize, BufferUsage.Uniform | BufferUsage.CopyDst, "gui view"));
        _atlas = new GlyphAtlas(
            AtlasMode.Bitmap,
            new OutlineGlyphSource(font => fonts.Find((ulong)font)),
            PageSize,
            padding: 1,
            budgetPixelsPerFrame: glyphBudgetPixelsPerFrame);
    }

    /// <summary>The Device the renderer draws with.</summary>
    public Device Device => _device;

    /// <summary>The format of the targets the renderer draws into.</summary>
    public TextureFormat TargetFormat { get; }

    /// <summary>
    /// Records the draw of <paramref name="commands"/> into <paramref name="encoder"/>, and the Queue writes that feed it. The caller finishes and submits the encoder. The pass keeps what the target holds
    /// unless <paramref name="clear"/> is given, because the GUI is drawn over the frame the other Renderers made. Text comes from the text store of <paramref name="world"/>, images from
    /// <paramref name="assets"/>; an image whose sprite is not loaded is not drawn, and neither is text whose font set is empty.
    /// </summary>
    public GuiRenderStats Record(CommandEncoder encoder, in GuiRenderTarget target, ReadOnlySpan<GuiDrawCommand> commands, World world, AssetService assets, Color? clear = null)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(assets);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _frame++;
        _atlas.BeginFrame();
        var layouts = LayoutsFor(world.Text);

        // The first build asks the atlas for the glyphs it lacks; whatever its budget lets it generate is then in the atlas for the second.
        var missing = Build(commands, layouts, assets);
        if (missing > 0 && _atlas.Generate() > 0)
        {
            missing = Build(commands, layouts, assets);
        }

        UploadGlyphPages();
        if (_quads.Count == 0 && clear is null)
        {
            EvictUnusedGroups();
            return new GuiRenderStats(0, 0, missing);
        }

        EnsureQuadBuffer(_quads.Count);
        if (_quads.Count > 0)
        {
            _device.Queue.WriteBuffer(_quadBuffer, 0, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_quads)));
        }

        BitConverter.TryWriteBytes(_viewBytes.AsSpan(0, 4), (float)target.Width);
        BitConverter.TryWriteBytes(_viewBytes.AsSpan(4, 4), (float)target.Height);
        _device.Queue.WriteBuffer(_viewBuffer, 0, _viewBytes);
        var pass = encoder.BeginRenderPass(new RenderPassDescriptor(
            [new RenderPassColorAttachment(target.Texture, clear is null ? LoadOp.Load : LoadOp.Clear, StoreOp.Store, clear ?? default)],
            Label: "gui"));
        var drawn = 0;
        if (_batches.Count > 0)
        {
            pass.SetPipeline(_pipeline);
            pass.SetBindGroup(0, _frameGroup, []);
            foreach (var batch in _batches)
            {
                pass.SetBindGroup(1, GroupOf(batch));
                pass.Draw(6, (uint)batch.Count, 0, (uint)batch.First);
                drawn += batch.Count;
            }
        }

        pass.End();
        EvictUnusedGroups();
        return new GuiRenderStats(drawn, _batches.Count, missing);
    }

    /// <summary>Destroys the renderer's GPU objects. The Device frees them once the frames in flight are done with them.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var group in _spriteGroups.Values)
        {
            _device.Destroy(group.Group);
        }

        _spriteGroups.Clear();
        foreach (var page in _glyphPages.Values)
        {
            page.Destroy(_device);
        }

        _glyphPages.Clear();
        if (_frameGroup.Value != 0)
        {
            _device.Destroy(_frameGroup);
        }

        if (_quadBuffer.Value != 0)
        {
            _device.Destroy(_quadBuffer);
        }

        _device.Destroy(_viewBuffer);
        _device.Destroy(_whiteGroup);
        _device.Destroy(_white);
        _device.Destroy(_nearest);
        _device.Destroy(_pipeline);
        _device.Destroy(_shader);
        _device.Destroy(_pipelineLayout);
        _device.Destroy(_pageLayout);
        _device.Destroy(_frameLayout);
    }

    private static GuiPixelRect Cut(in GuiPixelRect rect, in GuiPixelRect clip) => rect.Intersect(clip);

    private TextLayoutService LayoutsFor(TextStore store)
    {
        if (_layouts is null || !ReferenceEquals(_layoutStore, store))
        {
            _layouts = new TextLayoutService(store, new GuiFonts.Provider(_fonts));
            _layoutStore = store;
        }
        else if (_frame % 600 == 0)
        {
            _layouts.Sweep();
        }

        return _layouts;
    }

    /// <summary>Turns the commands into quads and batches. Returns the number of glyphs the atlas does not hold yet.</summary>
    private int Build(ReadOnlySpan<GuiDrawCommand> commands, TextLayoutService layouts, AssetService assets)
    {
        _quads.Clear();
        _batches.Clear();
        var missing = 0;
        foreach (var command in commands)
        {
            switch (command.Kind)
            {
                case GuiDrawKind.Rect:
                    AddQuad(command.Bounds, command.Clip, default, command.Color, 0u, Source.White, null, 0);
                    break;
                case GuiDrawKind.Image:
                    if (assets.TryGet(new AssetRef<SpriteAsset>(command.Image), out var sprite) && sprite is not null)
                    {
                        var frame = sprite.Frame;
                        AddQuad(command.Bounds, command.Clip, new Vector4(frame.U0, frame.V0, frame.U1, frame.V1), command.Color, 1u, Source.Sprite, sprite.Atlas, frame.Page);
                    }

                    break;
                case GuiDrawKind.Text:
                    missing += AddText(command, layouts);
                    break;
            }
        }

        return missing;
    }

    private int AddText(in GuiDrawCommand command, TextLayoutService layouts)
    {
        if (_fonts.Count == 0 || (command.Text.IsNone && command.Literal is null) || command.TextSize <= 0f)
        {
            return 0;
        }

        var style = new TextStyle(command.Font, command.TextSize, 1f, TextAlign.Start, command.Wrap ? TextWrap.Word : TextWrap.None, TextDirection.Ltr, AtlasMode.Bitmap);
        var width = command.Wrap ? Math.Max(command.Bounds.Width, 1f) : float.PositiveInfinity;
        var layout = command.Text.IsNone ? layouts.Layout(command.Literal!, style, width) : layouts.Layout(command.Text, style, width);
        var bounds = command.Bounds;
        var (x, y) = command.Placement switch
        {
            GuiTextPlacement.Center => (bounds.X + ((bounds.Width - layout.Width) * 0.5f), bounds.Y + ((bounds.Height - layout.Height) * 0.5f)),
            GuiTextPlacement.MiddleLeft => (bounds.X, bounds.Y + ((bounds.Height - layout.Height) * 0.5f)),
            _ => (bounds.X, bounds.Y),
        };

        _glyphQuads.Clear();
        var missing = TextQuads.Build(layout, _atlas, MathF.Round(x), MathF.Round(y), _glyphQuads);
        var size = (float)_atlas.PageSize;
        foreach (var glyph in _glyphQuads)
        {
            var rect = new GuiPixelRect(glyph.X0, glyph.Y0, glyph.X1 - glyph.X0, glyph.Y1 - glyph.Y0);
            var uv = new Vector4(glyph.TexX / size, glyph.TexY / size, (glyph.TexX + glyph.TexWidth) / size, (glyph.TexY + glyph.TexHeight) / size);
            var tint = new Vector4(((glyph.Color >> 24) & 255) / 255f, ((glyph.Color >> 16) & 255) / 255f, ((glyph.Color >> 8) & 255) / 255f, (glyph.Color & 255) / 255f);
            AddQuad(rect, command.Clip, uv, command.Color * tint, 2u, Source.Glyph, null, glyph.PageId);
        }

        return missing;
    }

    private void AddQuad(in GuiPixelRect rect, in GuiPixelRect clip, Vector4 uv, Vector4 color, uint mode, Source source, SpriteAtlas? atlas, int page)
    {
        var cut = Cut(rect, clip);
        if (cut.IsEmpty || rect.Width <= 0f || rect.Height <= 0f)
        {
            return;
        }

        if (cut != rect)
        {
            // The texture coordinates follow the cut: a clipped image shows the part of itself that is inside, not a squeezed copy.
            var left = (cut.X - rect.X) / rect.Width;
            var top = (cut.Y - rect.Y) / rect.Height;
            var right = (cut.Right - rect.X) / rect.Width;
            var bottom = (cut.Bottom - rect.Y) / rect.Height;
            uv = new Vector4(
                uv.X + ((uv.Z - uv.X) * left),
                uv.Y + ((uv.W - uv.Y) * top),
                uv.X + ((uv.Z - uv.X) * right),
                uv.Y + ((uv.W - uv.Y) * bottom));
        }

        var first = _quads.Count;
        _quads.Add(new GuiQuad(new Vector4(cut.X, cut.Y, cut.Right, cut.Bottom), uv, color, mode));
        if (_batches.Count > 0)
        {
            var last = _batches[^1];
            if (last.Source == source && ReferenceEquals(last.Atlas, atlas) && last.Page == page)
            {
                _batches[^1] = last with { Count = last.Count + 1 };
                return;
            }
        }

        _batches.Add(new Batch(source, atlas, page, first, 1));
    }

    private void UploadGlyphPages()
    {
        foreach (var upload in _atlas.TakeUploads())
        {
            var page = upload.Page;
            if (page.Pixels is null)
            {
                continue;
            }

            if (!_glyphPages.TryGetValue(page.Id, out var gpu))
            {
                var texture = _device.CreateTexture(new TextureDescriptor((uint)page.Size, (uint)page.Size, TextureFormat.R8Unorm, TextureUsage.TextureBinding | TextureUsage.CopyDst, Label: "gui glyphs"));
                gpu = new GlyphPage(texture, MakeGroup(texture, _nearest, "gui glyph page"));
                _glyphPages[page.Id] = gpu;
            }

            // Whole rows: a row of a 512-texel page is 512 bytes, which every Backend takes, and the changed rectangle is usually only a few rows.
            var rowBytes = page.Size * page.BytesPerPixel;
            var data = page.Pixels.AsSpan(upload.Y * rowBytes, upload.Height * rowBytes);
            _device.Queue.WriteTexture(gpu.Texture, new TextureWriteRegion(0, 0, (uint)upload.Y, (uint)page.Size, (uint)upload.Height, (uint)rowBytes), data);
        }

        foreach (var id in _atlas.TakeReleasedPageIds())
        {
            if (_glyphPages.Remove(id, out var gone))
            {
                gone.Destroy(_device);
            }
        }
    }

    private BindGroupHandle GroupOf(in Batch batch)
    {
        switch (batch.Source)
        {
            case Source.Glyph:
                if (_glyphPages.TryGetValue(batch.Page, out var glyphs))
                {
                    return glyphs.Group;
                }

                return _whiteGroup;
            case Source.Sprite:
                var key = (batch.Atlas!, batch.Page);
                if (!_spriteGroups.TryGetValue(key, out var sprites))
                {
                    var group = MakeGroup(batch.Atlas!.PageTexture(batch.Page), batch.Atlas.Sampler, "gui sprite page");
                    sprites = new SpriteGroup(group);
                    _spriteGroups[key] = sprites;
                }

                sprites.LastUsed = _frame;
                return sprites.Group;
            default:
                return _whiteGroup;
        }
    }

    private BindGroupHandle MakeGroup(TextureHandle texture, SamplerHandle sampler, string label) =>
        _device.CreateBindGroup(new BindGroupDescriptor(_pageLayout, [BindGroupEntry.ForTexture(0, texture), BindGroupEntry.ForSampler(1, sampler)], label));

    private void EvictUnusedGroups()
    {
        List<(SpriteAtlas, int)>? stale = null;
        foreach (var (key, group) in _spriteGroups)
        {
            if (_frame - group.LastUsed > UnusedFramesBeforeEviction)
            {
                (stale ??= []).Add(key);
            }
        }

        if (stale is null)
        {
            return;
        }

        foreach (var key in stale)
        {
            _device.Destroy(_spriteGroups[key].Group);
            _spriteGroups.Remove(key);
        }
    }

    private void EnsureQuadBuffer(int quads)
    {
        if (quads <= _quadCapacity && _quadBuffer.Value != 0)
        {
            return;
        }

        var capacity = Math.Max(256, Math.Max(quads, _quadCapacity * 2));
        if (_frameGroup.Value != 0)
        {
            _device.Destroy(_frameGroup);
        }

        if (_quadBuffer.Value != 0)
        {
            _device.Destroy(_quadBuffer);
        }

        _quadBuffer = _device.CreateBuffer(new BufferDescriptor((ulong)capacity * GuiQuad.Size, BufferUsage.Storage | BufferUsage.CopyDst, "gui quads"));
        _quadCapacity = capacity;
        _frameGroup = _device.CreateBindGroup(new BindGroupDescriptor(
            _frameLayout,
            [BindGroupEntry.ForBuffer(0, _viewBuffer, 0, ViewSize), BindGroupEntry.ForBuffer(1, _quadBuffer)],
            "gui frame"));
    }

    private enum Source : byte
    {
        White,
        Sprite,
        Glyph,
    }

    private readonly record struct Batch(Source Source, SpriteAtlas? Atlas, int Page, int First, int Count);

    /// <summary>One quad as the shader reads it: 64 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct GuiQuad(Vector4 rect, Vector4 uv, Vector4 color, uint mode)
    {
        public const int Size = 64;

        public readonly Vector4 Rect = rect;
        public readonly Vector4 Uv = uv;
        public readonly Vector4 Color = color;
        public readonly uint Mode = mode;
        public readonly uint Pad0;
        public readonly uint Pad1;
        public readonly uint Pad2;
    }

    private sealed class SpriteGroup(BindGroupHandle group)
    {
        public BindGroupHandle Group { get; } = group;

        public long LastUsed { get; set; }
    }

    private sealed class GlyphPage(TextureHandle texture, BindGroupHandle group)
    {
        public TextureHandle Texture { get; } = texture;

        public BindGroupHandle Group { get; } = group;

        public void Destroy(Device device)
        {
            device.Destroy(Group);
            device.Destroy(Texture);
        }
    }
}
