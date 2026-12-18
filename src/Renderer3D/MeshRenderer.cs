using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Graphics;
using DotNetGE.Rhi;

namespace DotNetGE.Renderer3D;

/// <summary>The texture a <see cref="MeshRenderer"/> draws into: a render attachment of the format the renderer was made for, and its size in pixels.</summary>
/// <param name="Texture">The texture.</param>
/// <param name="Width">Its width in pixels.</param>
/// <param name="Height">Its height in pixels.</param>
[UnstableApi]
public readonly record struct MeshRenderTarget(TextureHandle Texture, uint Width, uint Height);

/// <summary>What a <see cref="MeshRenderer"/> recorded for a frame.</summary>
/// <param name="Passes">The render passes: the shadow pass if there was one, two per camera that had something to draw (the lit pass into the floating-point target and the tone-mapping resolve), and one per camera that only cleared.</param>
/// <param name="Draws">The draw calls made for cameras, over all cameras.</param>
/// <param name="ShadowDraws">The draw calls of the shadow pass.</param>
/// <param name="Instances">The submesh instances the camera draw calls drew, over all cameras: at least <paramref name="Draws"/>, and more by as much as identical instances were batched into one draw (ADR 0037).</param>
/// <param name="ShadowInstances">The submesh instances the shadow pass drew.</param>
[UnstableApi]
public readonly record struct MeshRenderStats(int Passes, int Draws, int ShadowDraws, int Instances = 0, int ShadowInstances = 0);

/// <summary>
/// The 3D Renderer (ADR 0010): it draws the mesh instances of a frame through the RHI with a forward metallic-roughness PBR shader. When the frame has a directional light that casts shadows, it
/// first draws the casters' depth from the light into a shadow map rented from the Graphics Service's <see cref="TransientTexturePool"/>, one map for the frame, fitted to the casters' bounds. For
/// each camera, in increasing <see cref="Camera.Order"/>, it then records one render pass that clears a floating-point (<see cref="TextureFormat.Rgba16Float"/>) target and depth and draws the
/// camera's opaque and alpha-masked draws grouped by material and then its blended draws far to near into it, and a second pass that resolves it to the presentation target (ADR 0039): one triangle
/// that applies the camera's <see cref="Camera.ExposureStops"/> and a tone-mapping curve to the light, blended over the target, which the pass first clears to the camera's colour when the camera clears
/// and covers the whole target (otherwise it keeps what is there). A camera that clears and has nothing to draw only clears the target. The floating-point target comes from the pool, like the depth
/// buffer, and is not made again from frame to frame. All the objects of a frame
/// go through one storage buffer and each camera's constants through one uniform buffer at its own dynamic offset; materials are bound by bind groups kept between frames. Back faces are culled by
/// the pipeline's cull mode: a surface that is not double sided is drawn with back-face culling and one that is double sided with none (that variant is made the first time one is drawn). The shadow
/// map is a depth texture drawn by a depth-only pipeline with a hardware depth bias, which the lit shader reads back; a submesh whose Material is in alpha mask mode is drawn by a masked pipeline instead, whose
/// fragment stage samples the Material and discards what the lit shader discards (ADR 0038), made the first time one is drawn. Identical instances (the same mesh and the same override material) are given
/// consecutive slots of the object buffer and drawn together, one instanced draw per run of them in the lit pass and in the shadow pass, masked or not (ADR 0037); blended draws and deformed meshes are drawn singly.
/// The renderer owns its GPU objects and frees them in <see cref="Dispose"/>.
/// </summary>
[UnstableApi]
public sealed class MeshRenderer : IDisposable
{
    /// <summary>The most point lights a frame lights with.</summary>
    public const int MaxPointLights = 8;

    private const int FrameStride = 256;
    private const int FrameSize = 240;
    private const int LightMatrixSize = 64;
    private const int MaterialSize = 64;
    private const int LightBufferSize = MaxPointLights * 32;
    private const int UnusedFramesBeforeEviction = 120;
    private const TextureFormat DepthFormat = TextureFormat.Depth32Float;
    private const TextureFormat ShadowFormat = TextureFormat.Depth32Float;

    // The depth bias of the shadow pass (ADR 0035): the hardware adds the slope scale times the casters' largest depth slope, plus a few units of the depth format's resolution, to the stored depth, which
    // keeps a surface from shadowing itself where the shader's own offsets (below) are too small for a steep triangle.
    private static readonly DepthBias ShadowDepthBias = new(Constant: 4, SlopeScale: 1.5f);

    // The constants of the shadow test, in the terms of the light's own depth (0 to 1 over the fitted range) and of world units: a constant offset, an offset that grows as the surface
    // turns from the light, and how far along its normal the lit point is moved, in shadow-map texels, which grows the same way.
    private const float ShadowConstantBias = 0.0004f;
    private const float ShadowSlopeBias = 0.0015f;
    private const float ShadowNormalOffsetTexels = 1.5f;

    private readonly TransientTexturePool _pool;
    private readonly ToneMapResolve _toneMap;
    private readonly MeshBatcher _batcher = new();
    private readonly InstanceSlots _slots = new();
    private readonly BindGroupLayoutHandle _frameLayout;
    private readonly BindGroupLayoutHandle _materialLayout;
    private readonly BindGroupLayoutHandle _shadowLayout;
    private readonly PipelineLayoutHandle _litPipelineLayout;
    private readonly PipelineLayoutHandle _shadowPipelineLayout;
    private readonly ShaderModuleHandle _litShader;
    private readonly ShaderModuleHandle _shadowShader;
    private readonly RenderPipelineHandle _opaquePipeline;
    private readonly RenderPipelineHandle _blendPipeline;
    private RenderPipelineHandle _opaqueTwoSidedPipeline;
    private RenderPipelineHandle _blendTwoSidedPipeline;

    // The variants for instances whose transform reverses the winding (a negative determinant), by (blended ? 1 : 0) | (two sided ? 2 : 0); made the first time one is drawn.
    private readonly RenderPipelineHandle[] _mirroredPipelines = new RenderPipelineHandle[4];
    private readonly RenderPipelineHandle _shadowPipeline;
    private RenderPipelineHandle _shadowMaskedPipeline;
    private PipelineLayoutHandle _shadowMaskedLayout;
    private readonly TextureHandle _whiteTexture;
    private readonly TextureHandle _noShadowTexture;
    private readonly Dictionary<TextureWrap, SamplerHandle> _samplers = [];
    private readonly VertexBufferLayout[] _litVertices;
    private readonly VertexBufferLayout[] _shadowVertices;
    private readonly VertexBufferLayout[] _shadowMaskedVertices;
    private readonly ShaderModuleDescriptor? _skinnedPbrShader;
    private readonly ShaderModuleDescriptor? _skinnedShadowShader;
    private readonly Dictionary<SkinAsset, CachedSkin> _skins = new(ReferenceEqualityComparer.Instance);
    private readonly List<SkinAsset> _staleSkins = [];
    private readonly Dictionary<MaterialAsset, CachedMaterial> _materialGroups = new(ReferenceEqualityComparer.Instance);
    private readonly List<MeshCameraInput> _sortedCameras = [];
    private readonly List<Pass> _passes = [];
    private readonly List<MeshDraw> _draws = [];
    private readonly byte[] _frameBytes = new byte[FrameSize];
    private readonly byte[] _lightBytes = new byte[LightBufferSize];
    private ObjectData[] _objects = new ObjectData[64];
    private CachedSkin?[] _deformed = new CachedSkin?[64];
    private bool[] _mirrored = new bool[64];
    private int[] _blocks = new int[64];
    private Vector4[] _skinFrame = new Vector4[64];
    private int _skinFrameCount;
    private int _skinFrameCapacity;
    private SkinPipelines? _skinPipelines;
    private BufferHandle _skinFrameBuffer;
    private BufferHandle _frameBuffer;
    private BufferHandle _objectBuffer;
    private BufferHandle _lightBuffer;
    private BindGroupHandle _frameGroup;
    private BindGroupHandle _shadowGroup;
    private (BufferHandle Frame, BufferHandle Objects, BufferHandle Lights, TextureHandle Shadow) _frameGroupKey;
    private (BufferHandle Frame, BufferHandle Objects) _shadowGroupKey;
    private int _frameCapacity;
    private int _objectCapacity;
    private long _frame;
    private float _shadowTexel;
    private bool _sunCasts;
    private bool _disposed;

    /// <summary>
    /// Makes a renderer that draws into targets of <paramref name="targetFormat"/>, with the modules of <see cref="PbrShader"/>, <see cref="ShadowShader"/> and <see cref="ToneMapShader"/> in whatever
    /// format this Device's Backend takes. <paramref name="pool"/> is where the depth buffer, the floating-point target and the shadow map are rented from; the renderer gives them back before
    /// <see cref="Record"/> returns.
    /// <paramref name="skinnedPbrShader"/> and <paramref name="skinnedShadowShader"/> are the modules of <see cref="PbrShader.SkinnedWgsl"/> and <see cref="ShadowShader.SkinnedWgsl"/> (ADR 0028): with them
    /// the renderer deforms a mesh whose candidate carries a <see cref="MeshDeformation"/>, making their pipelines the first time one is drawn, and without them such a mesh is drawn in its bind pose.
    /// </summary>
    public MeshRenderer(
        Device device,
        ShaderModuleDescriptor pbrShader,
        ShaderModuleDescriptor shadowShader,
        ShaderModuleDescriptor toneMapShader,
        TextureFormat targetFormat,
        TransientTexturePool pool,
        uint shadowMapSize = 2048,
        ShaderModuleDescriptor? skinnedPbrShader = null,
        ShaderModuleDescriptor? skinnedShadowShader = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(pbrShader);
        ArgumentNullException.ThrowIfNull(shadowShader);
        ArgumentNullException.ThrowIfNull(toneMapShader);
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentOutOfRangeException.ThrowIfZero(shadowMapSize);
        Device = device;
        TargetFormat = targetFormat;
        ShadowMapSize = shadowMapSize;
        _pool = pool;
        _skinnedPbrShader = skinnedPbrShader;
        _skinnedShadowShader = skinnedShadowShader;
        _frameLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Vertex | ShaderStage.Fragment, BindingKind.UniformBuffer, HasDynamicOffset: true, MinBindingSize: FrameSize),
            new BindGroupLayoutEntry(1, ShaderStage.Vertex, BindingKind.ReadOnlyStorageBuffer),
            new BindGroupLayoutEntry(2, ShaderStage.Fragment, BindingKind.ReadOnlyStorageBuffer),
            new BindGroupLayoutEntry(3, ShaderStage.Fragment, BindingKind.SampledTexture, SampleType: TextureSampleType.UnfilterableFloat),
        ],
            "mesh frame"));
        _materialLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.UniformBuffer, MinBindingSize: MaterialSize),
            new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(2, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(3, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(4, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(5, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(6, ShaderStage.Fragment, BindingKind.Sampler),
            new BindGroupLayoutEntry(7, ShaderStage.Fragment, BindingKind.Sampler),
            new BindGroupLayoutEntry(8, ShaderStage.Fragment, BindingKind.Sampler),
            new BindGroupLayoutEntry(9, ShaderStage.Fragment, BindingKind.Sampler),
            new BindGroupLayoutEntry(10, ShaderStage.Fragment, BindingKind.Sampler),
        ],
            "mesh material"));
        _shadowLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Vertex, BindingKind.UniformBuffer, HasDynamicOffset: true, MinBindingSize: LightMatrixSize),
            new BindGroupLayoutEntry(1, ShaderStage.Vertex, BindingKind.ReadOnlyStorageBuffer),
        ],
            "mesh shadow"));
        _litPipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([_frameLayout, _materialLayout], "meshes"));
        _shadowPipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([_shadowLayout], "mesh shadows"));
        _litShader = device.CreateShaderModule(pbrShader);
        _shadowShader = device.CreateShaderModule(shadowShader);
        _toneMap = new ToneMapResolve(device, toneMapShader, targetFormat);
        _litVertices =
        [
            new VertexBufferLayout(
                MeshAsset.VertexStride,
                [
                    new VertexAttribute(VertexFormat.Float32x3, MeshAsset.PositionOffset, 0),
                    new VertexAttribute(VertexFormat.Float32x3, MeshAsset.NormalOffset, 1),
                    new VertexAttribute(VertexFormat.Float32x2, MeshAsset.UvOffset, 2),
                    new VertexAttribute(VertexFormat.Float32x4, MeshAsset.TangentOffset, 3),
                ]),
        ];
        _shadowVertices = [new VertexBufferLayout(MeshAsset.VertexStride, [new VertexAttribute(VertexFormat.Float32x3, MeshAsset.PositionOffset, 0)])];
        _shadowMaskedVertices =
        [
            new VertexBufferLayout(
                MeshAsset.VertexStride,
                [
                    new VertexAttribute(VertexFormat.Float32x3, MeshAsset.PositionOffset, 0),
                    new VertexAttribute(VertexFormat.Float32x2, MeshAsset.UvOffset, 1),
                ]),
        ];
        _opaquePipeline = LitPipeline(_litPipelineLayout, _litShader, BlendMode.Opaque, CullMode.Back, "meshes opaque");
        _blendPipeline = LitPipeline(_litPipelineLayout, _litShader, BlendMode.Alpha, CullMode.Back, "meshes blend");
        _shadowPipeline = ShadowPipeline(_shadowPipelineLayout, _shadowShader, "mesh shadows");
        _samplers.Add(TextureWrap.Repeat, CreateSampler(TextureWrap.Repeat));
        _whiteTexture = device.CreateTexture(new TextureDescriptor(1, 1, TextureFormat.Rgba8Unorm, TextureUsage.TextureBinding | TextureUsage.CopyDst, Label: "mesh white"));
        device.Queue.WriteTexture(_whiteTexture, new TextureWriteRegion(0, 0, 0, 1, 1, 4), new byte[] { 255, 255, 255, 255 });
        _noShadowTexture = device.CreateTexture(new TextureDescriptor(1, 1, TextureFormat.R32Float, TextureUsage.TextureBinding | TextureUsage.CopyDst, Label: "mesh no shadow"));
        device.Queue.WriteTexture(_noShadowTexture, new TextureWriteRegion(0, 0, 0, 1, 1, 4), BitConverter.GetBytes(1f));
        _lightBuffer = device.CreateBuffer(new BufferDescriptor(LightBufferSize, BufferUsage.Storage | BufferUsage.CopyDst, "mesh lights"));
    }

    /// <summary>The Device the renderer draws with.</summary>
    public Device Device { get; }

    /// <summary>The format of the targets the renderer draws into.</summary>
    public TextureFormat TargetFormat { get; }

    /// <summary>The width and height of the shadow map in texels.</summary>
    public uint ShadowMapSize { get; }

    /// <summary>
    /// Whether identical mesh instances (the same mesh and the same override material) are drawn together, one instanced draw per run of them (ADR 0037). It is on by default. Off, every instance of every submesh
    /// is a draw of its own in the order the batcher gives, which is what the renderer did before instancing: a Case or a golden compares the two, and a Backend whose instance index is suspect can fall back to it.
    /// </summary>
    public bool InstancingEnabled { get; set; } = true;

    /// <summary>
    /// Records the draw of <paramref name="meshes"/> lit by <paramref name="lights"/> as seen by <paramref name="cameras"/> into <paramref name="encoder"/>, and the Queue writes that feed it. The
    /// caller finishes and submits the encoder. A camera with an empty viewport is skipped; a camera with a part of the target as its viewport draws only there, but does not clear (the RHI has no
    /// scissor, so a partial clear cannot be made).
    /// </summary>
    public MeshRenderStats Record(CommandEncoder encoder, in MeshRenderTarget target, ReadOnlySpan<MeshCameraInput> cameras, ReadOnlySpan<MeshCandidate> meshes, ReadOnlySpan<MeshLight> lights)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _frame++;

        CameraOrder.Collect(cameras, _sortedCameras);

        // What every camera and the shadow pass share: the objects, the lights and the light's view of the casters.
        WriteObjects(meshes);
        var frame = CollectLights(lights);
        var shadow = FitShadow(meshes, frame, out var shadowMatrix, out var casterCount);
        EnsureFrameBuffer(_sortedCameras.Count + 1);
        EnsureObjectBuffer(meshes.Length);

        TextureHandle shadowMap = default;
        var passes = 0;
        var shadowDraws = 0;
        var shadowInstances = 0;
        var instances = 0;
        if (shadow)
        {
            shadowMap = _pool.Rent(ShadowMapSize, ShadowMapSize, ShadowFormat, TextureUsage.RenderAttachment | TextureUsage.TextureBinding, "mesh shadow map");
            WriteFrameSlot(_sortedCameras.Count, default(FrameData) with { ViewProjection = shadowMatrix });
            var pass = encoder.BeginRenderPass(new RenderPassDescriptor(
                [],
                new RenderPassDepthAttachment(shadowMap, LoadOp.Clear, StoreOp.Store),
                "mesh shadows"));
            passes++;
            ReadOnlySpan<uint> lightOffset = [(uint)(_sortedCameras.Count * FrameStride)];
            BufferHandle lastVertices = default;
            var bound = -1;
            CachedSkin? lastSkin = null;
            MaterialAsset? lastMaterial = null;
            for (var slot = 0; slot < meshes.Length; slot++)
            {
                var i = _slots.CandidateAt(slot);
                ref readonly var candidate = ref meshes[i];
                if ((candidate.Flags & MeshInstanceFlags.NoCastShadows) != 0)
                {
                    continue;
                }

                var skin = _deformed[i];
                var mesh = candidate.Mesh;
                // The casters after this one that share its mesh and its override material (so its Material, which a masked caster samples), sit in the slots that follow and are not deformed are drawn with it:
                // the shadow shader reads the object by its instance index and a masked one reads the Material, bound once for the run.
                var run = 1;
                if (skin is null && _slots.Grouped)
                {
                    while (slot + run < meshes.Length && CastsInRun(meshes, slot + run, in candidate))
                    {
                        run++;
                    }
                }

                foreach (var submesh in mesh.Submeshes)
                {
                    if (submesh.IndexCount <= 0)
                    {
                        continue;
                    }

                    // An alpha-masked caster is drawn by a pipeline that samples its material, any other by the depth-only one (ADR 0038); a deformed caster has pipelines of its own too, whose layouts add the skin's group.
                    // A pipeline with another layout may drop the groups bound before it, so the light's group is bound again after each switch, and the skin's and the material's with it.
                    var material = candidate.MaterialOverride ?? submesh.Material;
                    var masked = material.AlphaMode == MaterialAlphaMode.Mask;
                    var variant = (skin is not null ? 1 : 0) | (masked ? 2 : 0);
                    if (variant != bound)
                    {
                        bound = variant;
                        pass.SetPipeline(ShadowCasterPipeline(skin is not null, masked));
                        pass.SetBindGroup(0, ShadowGroup(), lightOffset);
                        lastSkin = null;
                        lastMaterial = null;
                    }

                    if (skin is not null && !ReferenceEquals(skin, lastSkin))
                    {
                        pass.SetBindGroup(1, skin.Group);
                        lastSkin = skin;
                    }

                    if (masked && !ReferenceEquals(material, lastMaterial))
                    {
                        pass.SetBindGroup(skin is not null ? 2u : 1u, MaterialGroup(material));
                        lastMaterial = material;
                    }

                    if (mesh.VertexBuffer != lastVertices)
                    {
                        pass.SetVertexBuffer(0, mesh.VertexBuffer);
                        pass.SetIndexBuffer(mesh.IndexBuffer, mesh.IndexFormat);
                        lastVertices = mesh.VertexBuffer;
                    }

                    pass.DrawIndexed((uint)submesh.IndexCount, (uint)run, (uint)submesh.FirstIndex, 0, (uint)slot);
                    shadowDraws++;
                    shadowInstances += run;
                }

                slot += run - 1;
            }

            pass.End();
        }

        // The camera passes. The depth buffer is rented once and cleared by each pass.
        TextureHandle depth = default;
        TextureHandle hdr = default;
        var drawn = 0;
        _toneMap.EnsureCameras(_sortedCameras.Count);
        _passes.Clear();
        _draws.Clear();
        for (var c = 0; c < _sortedCameras.Count; c++)
        {
            var input = _sortedCameras[c];
            var view = MeshCameraView.Create(input.Camera, input.World, target.Width, target.Height);
            _batcher.Build(view, meshes);
            var first = _draws.Count;
            foreach (var draw in _batcher.Draws)
            {
                _draws.Add(draw);
            }

            if (_slots.Grouped)
            {
                GroupOpaqueDraws(first, _batcher.OpaqueCount);
            }

            _passes.Add(new Pass(c, view, first, _batcher.OpaqueCount, _draws.Count - first - _batcher.OpaqueCount));
        }

        foreach (var pass in _passes)
        {
            var camera = _sortedCameras[pass.Camera].Camera;
            var viewport = CameraMath.ViewportPixels(camera, target.Width, target.Height);
            var coversTarget = camera.ViewportX <= 0 && camera.ViewportY <= 0 && camera.ViewportWidth >= 1 && camera.ViewportHeight >= 1;
            var clears = (camera.Flags & CameraFlags.ClearsColor) != 0 && coversTarget;
            var count = pass.OpaqueCount + pass.BlendedCount;
            if (!clears && count == 0)
            {
                continue;
            }

            var clearColor = new Color(camera.ClearColor.X, camera.ClearColor.Y, camera.ClearColor.Z, camera.ClearColor.W);
            if (count == 0)
            {
                // Nothing to draw: the camera only clears, so the presentation target is cleared with no floating-point target in between.
                encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target.Texture, LoadOp.Clear, StoreOp.Store, clearColor)], null, "meshes clear")).End();
                passes++;
                continue;
            }

            if (depth.Value == 0)
            {
                depth = _pool.Rent(target.Width, target.Height, DepthFormat, TextureUsage.RenderAttachment, "mesh depth");
                hdr = _pool.Rent(target.Width, target.Height, ToneMapResolve.HdrFormat, TextureUsage.RenderAttachment | TextureUsage.TextureBinding, "mesh hdr");
            }

            var data = frame with
            {
                ViewProjection = pass.View.Clip,
                SunViewProjection = shadowMatrix,
                Camera = new Vector4(pass.View.Position, shadow ? 1 : 0),
                Viewport = new Vector4(viewport.X, viewport.Y, viewport.X + viewport.Width, viewport.Y + viewport.Height),
                Shadow = new Vector4(ShadowMapSize, ShadowConstantBias, ShadowSlopeBias, shadow ? ShadowNormalOffsetTexels * _shadowTexel : 0),
            };
            WriteFrameSlot(pass.Camera, data);

            // The camera's meshes are lit into the floating-point target, which starts as nothing drawn (coverage 0), and resolved over the presentation target below.
            var encoderPass = encoder.BeginRenderPass(new RenderPassDescriptor(
                [new RenderPassColorAttachment(hdr, LoadOp.Clear, StoreOp.Store, default)],
                new RenderPassDepthAttachment(depth, LoadOp.Clear, StoreOp.Discard),
                "meshes"));
            passes++;

            // The camera's draws.
            {
                var frameGroup = FrameGroup(shadow ? shadowMap : _noShadowTexture);
                ReadOnlySpan<uint> frameOffset = [(uint)(pass.Camera * FrameStride)];
                BufferHandle lastVertices = default;
                MaterialAsset? lastMaterial = null;
                CachedSkin? lastSkin = null;
                RenderPipelineHandle bound = default;
                var skinnedBound = false;
                for (var d = 0; d < count;)
                {
                    var draw = _draws[pass.FirstDraw + d];
                    var skin = _deformed[draw.Candidate];
                    var twoSided = draw.Material.DoubleSided;
                    var mirrored = _mirrored[draw.Candidate];
                    var wanted = skin is null ? LitPipeline(draw.Blended, twoSided, mirrored) : SkinnedLitPipeline(draw.Blended, twoSided, mirrored);
                    if (wanted != bound)
                    {
                        // The skinned pipelines have a layout of their own (the skin's group after the frame's and the material's), so crossing between them and the plain ones binds everything again.
                        var crossed = bound.Value == 0 || (skin is not null) != skinnedBound;
                        encoderPass.SetPipeline(wanted);
                        bound = wanted;
                        skinnedBound = skin is not null;
                        if (crossed)
                        {
                            encoderPass.SetBindGroup(0, frameGroup, frameOffset);
                            lastMaterial = null;
                            lastSkin = null;
                        }
                    }

                    var mesh = meshes[draw.Candidate].Mesh;
                    if (mesh.VertexBuffer != lastVertices)
                    {
                        encoderPass.SetVertexBuffer(0, mesh.VertexBuffer);
                        encoderPass.SetIndexBuffer(mesh.IndexBuffer, mesh.IndexFormat);
                        lastVertices = mesh.VertexBuffer;
                    }

                    if (!ReferenceEquals(draw.Material, lastMaterial))
                    {
                        encoderPass.SetBindGroup(1, MaterialGroup(draw.Material));
                        lastMaterial = draw.Material;
                    }

                    if (skin is not null && !ReferenceEquals(skin, lastSkin))
                    {
                        encoderPass.SetBindGroup(2, skin.Group);
                        lastSkin = skin;
                    }

                    // The opaque draws after this one that are the same submesh of the same mesh and material, are not deformed and sit in the slots that follow are made with it as one instanced draw. Culling leaves a gap in
                    // the slots, which ends a run; the blended draws are in far-to-near order, so they stay single.
                    var slot = _slots.SlotOf(draw.Candidate);
                    var run = 1;
                    if (skin is null && d < pass.OpaqueCount && _slots.Grouped)
                    {
                        while (d + run < pass.OpaqueCount && Continues(draw, _draws[pass.FirstDraw + d + run], slot + run, meshes))
                        {
                            run++;
                        }
                    }

                    var submesh = mesh.Submeshes[draw.Submesh];
                    encoderPass.DrawIndexed((uint)submesh.IndexCount, (uint)run, (uint)submesh.FirstIndex, 0, (uint)slot);
                    drawn++;
                    instances += run;
                    d += run;
                }
            }

            encoderPass.End();

            // The resolve: the exposed colour through the tone-mapping curve, over what the presentation target holds (the camera's clear colour when it clears, else an earlier camera's picture).
            _toneMap.WriteExposure(pass.Camera, camera.ExposureStops);
            var resolvePass = encoder.BeginRenderPass(new RenderPassDescriptor(
                [new RenderPassColorAttachment(target.Texture, clears ? LoadOp.Clear : LoadOp.Load, StoreOp.Store, clearColor)],
                null,
                "meshes tone map"));
            passes++;
            _toneMap.Draw(resolvePass, hdr, pass.Camera);
            resolvePass.End();
        }

        if (shadow)
        {
            _pool.Return(shadowMap);
        }

        if (depth.Value != 0)
        {
            _pool.Return(depth);
            _pool.Return(hdr);
        }

        EvictUnusedMaterialGroups();
        EvictUnusedSkins();
        return new MeshRenderStats(passes, drawn, shadowDraws, instances, shadowInstances);
    }

    /// <summary>
    /// Whether <paramref name="next"/> is one more instance of <paramref name="first"/>'s draw: the same submesh of the same mesh with the same material, not deformed, mirrored or not as <paramref name="first"/> is
    /// (a mirrored instance is drawn with the other front face, so it is a draw of its own), and in slot <paramref name="slot"/>.
    /// </summary>
    private bool Continues(in MeshDraw first, in MeshDraw next, int slot, ReadOnlySpan<MeshCandidate> meshes) =>
        next.Submesh == first.Submesh
        && _slots.SlotOf(next.Candidate) == slot
        && ReferenceEquals(next.Material, first.Material)
        && ReferenceEquals(meshes[next.Candidate].Mesh, meshes[first.Candidate].Mesh)
        && _deformed[next.Candidate] is null
        && _mirrored[next.Candidate] == _mirrored[first.Candidate];

    /// <summary>
    /// Orders the opaque draws of one camera, <paramref name="count"/> of them from <paramref name="first"/> in the draw list, so identical instances are next to each other: the batcher grouped them by material
    /// and put each material's draws in input order, and this puts each material's draws in the order of <see cref="InstanceOrder"/>. The materials keep their order.
    /// </summary>
    private void GroupOpaqueDraws(int first, int count)
    {
        var draws = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_draws).Slice(first, count);
        var order = new InstanceOrder(_slots);
        var start = 0;
        while (start < draws.Length)
        {
            var end = start + 1;
            while (end < draws.Length && ReferenceEquals(draws[end].Material, draws[start].Material))
            {
                end++;
            }

            if (end - start > 1)
            {
                draws.Slice(start, end - start).Sort(order);
            }

            start = end;
        }
    }

    /// <summary>Whether the candidate in <paramref name="slot"/> casts a shadow, is not deformed and has the mesh and the override material of <paramref name="first"/>, so the shadow draw of the slot before it can take it as one more instance (a masked caster samples its Material, so the override has to be the same).</summary>
    private bool CastsInRun(ReadOnlySpan<MeshCandidate> meshes, int slot, in MeshCandidate first)
    {
        var i = _slots.CandidateAt(slot);
        return (meshes[i].Flags & MeshInstanceFlags.NoCastShadows) == 0 && _deformed[i] is null && ReferenceEquals(meshes[i].Mesh, first.Mesh) && ReferenceEquals(meshes[i].MaterialOverride, first.MaterialOverride);
    }

    /// <summary>Destroys the renderer's GPU objects. The Device frees them once the frames in flight are done with them.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var group in _materialGroups.Values)
        {
            group.Destroy(Device);
        }

        _materialGroups.Clear();
        foreach (var skin in _skins.Values)
        {
            skin.Destroy(Device);
        }

        _skins.Clear();
        _skinPipelines?.Destroy(Device);
        _toneMap.Dispose();
        DestroyIfSet(ref _skinFrameBuffer);
        DestroyIfSet(ref _frameGroup);
        DestroyIfSet(ref _shadowGroup);
        DestroyIfSet(ref _frameBuffer);
        DestroyIfSet(ref _objectBuffer);
        DestroyIfSet(ref _lightBuffer);
        Device.Destroy(_opaquePipeline);
        Device.Destroy(_blendPipeline);
        DestroyIfSet(ref _opaqueTwoSidedPipeline);
        DestroyIfSet(ref _blendTwoSidedPipeline);
        for (var i = 0; i < _mirroredPipelines.Length; i++)
        {
            DestroyIfSet(ref _mirroredPipelines[i]);
        }

        Device.Destroy(_shadowPipeline);
        if (_shadowMaskedPipeline.Value != 0)
        {
            Device.Destroy(_shadowMaskedPipeline);
            Device.Destroy(_shadowMaskedLayout);
        }

        Device.Destroy(_litShader);
        Device.Destroy(_shadowShader);
        Device.Destroy(_litPipelineLayout);
        Device.Destroy(_shadowPipelineLayout);
        Device.Destroy(_frameLayout);
        Device.Destroy(_materialLayout);
        Device.Destroy(_shadowLayout);
        foreach (var sampler in _samplers.Values)
        {
            Device.Destroy(sampler);
        }

        _samplers.Clear();
        Device.Destroy(_whiteTexture);
        Device.Destroy(_noShadowTexture);
    }

    private void WriteObjects(ReadOnlySpan<MeshCandidate> meshes)
    {
        if (_objects.Length < meshes.Length)
        {
            Array.Resize(ref _objects, Math.Max(meshes.Length, _objects.Length * 2));
        }

        if (_deformed.Length < meshes.Length)
        {
            Array.Resize(ref _deformed, Math.Max(meshes.Length, _deformed.Length * 2));
        }

        if (_blocks.Length < meshes.Length)
        {
            Array.Resize(ref _blocks, Math.Max(meshes.Length, _blocks.Length * 2));
        }

        if (_mirrored.Length < meshes.Length)
        {
            Array.Resize(ref _mirrored, Math.Max(meshes.Length, _mirrored.Length * 2));
        }

        _skinFrameCount = 0;
        for (var i = 0; i < meshes.Length; i++)
        {
            _blocks[i] = PrepareDeformation(meshes[i], out var skin);
            _deformed[i] = skin;

            // A transform with a negative determinant (a scale of -1 along one axis, say) turns a mesh inside out: its triangles wind the other way round on the screen.
            _mirrored[i] = meshes[i].World.GetDeterminant() < 0;
        }

        // An object's slot is where its data sits, and the draw's first instance is the slot of the draw's first object: identical instances share consecutive slots so one draw can take them (ADR 0037).
        _slots.Assign(meshes, InstancingEnabled);
        for (var slot = 0; slot < meshes.Length; slot++)
        {
            var i = _slots.CandidateAt(slot);
            var model = meshes[i].World;
            _objects[slot] = new ObjectData
            {
                Model = model,
                Normal = Matrix4x4.Invert(model, out var inverse) ? Matrix4x4.Transpose(inverse) : model,
                Flags = new Vector4((meshes[i].Flags & MeshInstanceFlags.NoReceiveShadows) == 0 ? 1 : 0, _blocks[i], 0, 0),
            };
        }

        EnsureObjectBuffer(meshes.Length);
        if (meshes.Length > 0)
        {
            Device.Queue.WriteBuffer(_objectBuffer, 0, MemoryMarshal.AsBytes(_objects.AsSpan(0, meshes.Length)));
        }

        WriteSkinFrame(meshes.Length);
    }

    /// <summary>
    /// Decides whether a candidate is deformed this frame and, if it is, appends its block to the frame's palette and returns the block's first index plus one (0 for a mesh that is not deformed); <paramref name="skin"/>
    /// is the skin's GPU data. A mesh is deformed when the renderer has the skinned shaders and the candidate has a skin with either joints (and a palette that has all the joints the skin names) or morph targets
    /// with a weight that is not 0; any other mesh is drawn as it is, which is its bind pose.
    /// </summary>
    private int PrepareDeformation(in MeshCandidate candidate, out CachedSkin? skin)
    {
        skin = null;
        if (_skinnedPbrShader is null || _skinnedShadowShader is null || candidate.Deformation is not { } deformation)
        {
            return 0;
        }

        var source = deformation.Skin;
        var targets = source.MorphTargetCount;
        var morphs = false;
        for (var t = 0; t < targets && !morphs; t++)
        {
            morphs = deformation.Morph[t] != 0;
        }

        var cached = SkinData(source);
        var joints = source.HasJoints && deformation.Joints is { } palette && palette.Length > cached.MaxJoint ? palette : null;
        if (joints is null && !morphs)
        {
            return 0;
        }

        EnsureSkinPipelines();
        cached.LastUsed = _frame;
        skin = cached;
        var jointCount = joints?.Length ?? 0;
        var first = _skinFrameCount;
        var needed = first + 3 + (4 * jointCount);
        if (_skinFrame.Length < needed)
        {
            Array.Resize(ref _skinFrame, Math.Max(needed, _skinFrame.Length * 2));
        }

        _skinFrame[first] = new Vector4(source.VertexCount, joints is null ? 0 : 1, source.HasJoints ? source.VertexCount * 2 : 0, 0);
        for (var half = 0; half < 2; half++)
        {
            _skinFrame[first + 1 + half] = new Vector4(
                Weight(deformation.Morph, targets, (half * 4) + 0),
                Weight(deformation.Morph, targets, (half * 4) + 1),
                Weight(deformation.Morph, targets, (half * 4) + 2),
                Weight(deformation.Morph, targets, (half * 4) + 3));
        }

        for (var j = 0; j < jointCount; j++)
        {
            var m = joints![j];
            var at = first + 3 + (4 * j);
            _skinFrame[at] = new Vector4(m.M11, m.M12, m.M13, m.M14);
            _skinFrame[at + 1] = new Vector4(m.M21, m.M22, m.M23, m.M24);
            _skinFrame[at + 2] = new Vector4(m.M31, m.M32, m.M33, m.M34);
            _skinFrame[at + 3] = new Vector4(m.M41, m.M42, m.M43, m.M44);
        }

        _skinFrameCount = needed;
        return first + 1;
    }

    private static float Weight(in MorphWeights weights, int targets, int index) => index < targets ? weights[index] : 0;

    /// <summary>Uploads the frame's palette blocks and makes sure every skin they use has a bind group over the buffer that holds them.</summary>
    private void WriteSkinFrame(int meshCount)
    {
        if (_skinFrameCount == 0)
        {
            return;
        }

        if (_skinFrameBuffer.Value == 0 || _skinFrameCount > _skinFrameCapacity)
        {
            _skinFrameCapacity = Math.Max(_skinFrameCount, _skinFrameCapacity * 2);
            DestroyIfSet(ref _skinFrameBuffer);
            _skinFrameBuffer = Device.CreateBuffer(new BufferDescriptor((ulong)_skinFrameCapacity * 16, BufferUsage.Storage | BufferUsage.CopyDst, "mesh skin palette"));
        }

        Device.Queue.WriteBuffer(_skinFrameBuffer, 0, MemoryMarshal.AsBytes(_skinFrame.AsSpan(0, _skinFrameCount)));
        for (var i = 0; i < meshCount; i++)
        {
            if (_deformed[i] is { } skin && (skin.Group.Value == 0 || skin.GroupFrameBuffer != _skinFrameBuffer))
            {
                DestroyIfSet(ref skin.Group);
                skin.Group = Device.CreateBindGroup(new BindGroupDescriptor(
                    _skinPipelines!.Layout,
                    [BindGroupEntry.ForBuffer(0, _skinFrameBuffer), BindGroupEntry.ForBuffer(1, skin.Buffer)],
                    "mesh skin"));
                skin.GroupFrameBuffer = _skinFrameBuffer;
            }
        }
    }

    /// <summary>The GPU data of a skin: its joints and weights and its morph deltas as one storage buffer (see <see cref="SkinShader"/>), made the first time the skin is drawn.</summary>
    private CachedSkin SkinData(SkinAsset skin)
    {
        if (_skins.TryGetValue(skin, out var existing))
        {
            return existing;
        }

        var vertices = skin.VertexCount;
        var vectors = (skin.HasJoints ? vertices * 2 : 0) + (skin.MorphTargetCount * vertices * 2);
        var data = new float[Math.Max(vectors, 1) * 4];
        var at = 0;

        // An influence of weight 0 is skipped by the shader, so only the joints the skin really uses have to be in the palette.
        var used = skin.UsedJoints;
        var maxJoint = used.Length == 0 ? -1 : used[^1];
        if (skin.HasJoints)
        {
            var joints = skin.Joints;
            var weights = skin.Weights;
            for (var v = 0; v < vertices; v++)
            {
                for (var k = 0; k < SkinAsset.Influences; k++)
                {
                    data[at + k] = joints[(v * SkinAsset.Influences) + k];
                    data[at + 4 + k] = weights[(v * SkinAsset.Influences) + k];
                }

                at += 8;
            }
        }

        var positions = skin.PositionDeltas;
        var normals = skin.NormalDeltas;
        for (var t = 0; t < skin.MorphTargetCount; t++)
        {
            for (var v = 0; v < vertices; v++)
            {
                var delta = ((t * vertices) + v) * 3;
                positions.Slice(delta, 3).CopyTo(data.AsSpan(at, 3));
                if (skin.HasMorphNormals)
                {
                    normals.Slice(delta, 3).CopyTo(data.AsSpan(at + 4, 3));
                }

                at += 8;
            }
        }

        var buffer = Device.CreateBuffer(new BufferDescriptor((ulong)data.Length * sizeof(float), BufferUsage.Storage | BufferUsage.CopyDst, "mesh skin"));
        Device.Queue.WriteBuffer(buffer, 0, MemoryMarshal.AsBytes(data.AsSpan()));
        return _skins[skin] = new CachedSkin(buffer, maxJoint);
    }

    /// <summary>Makes the skinned variants of the shaders' pipelines the first time a deformed mesh is drawn.</summary>
    private void EnsureSkinPipelines()
    {
        if (_skinPipelines is not null)
        {
            return;
        }

        var layout = Device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Vertex, BindingKind.ReadOnlyStorageBuffer),
            new BindGroupLayoutEntry(1, ShaderStage.Vertex, BindingKind.ReadOnlyStorageBuffer),
        ],
            "mesh skin"));
        var litLayout = Device.CreatePipelineLayout(new PipelineLayoutDescriptor([_frameLayout, _materialLayout, layout], "meshes skinned"));
        var shadowLayout = Device.CreatePipelineLayout(new PipelineLayoutDescriptor([_shadowLayout, layout], "mesh shadows skinned"));
        var litShader = Device.CreateShaderModule(_skinnedPbrShader!);
        var shadowShader = Device.CreateShaderModule(_skinnedShadowShader!);
        _skinPipelines = new SkinPipelines(
            layout,
            litLayout,
            shadowLayout,
            litShader,
            shadowShader,
            LitPipeline(litLayout, litShader, BlendMode.Opaque, CullMode.Back, "meshes skinned opaque"),
            LitPipeline(litLayout, litShader, BlendMode.Alpha, CullMode.Back, "meshes skinned blend"),
            ShadowPipeline(shadowLayout, shadowShader, "mesh shadows skinned"));
    }

    /// <summary>
    /// A lit pipeline over <paramref name="layout"/> and <paramref name="shader"/> that blends as <paramref name="blend"/> and culls the faces <paramref name="cull"/> names; the front face is counterclockwise,
    /// as in glTF, unless <paramref name="mirrored"/> says the instances drawn with it have a transform that reverses the winding, which makes the clockwise triangles their front.
    /// </summary>
    private RenderPipelineHandle LitPipeline(PipelineLayoutHandle layout, ShaderModuleHandle shader, BlendMode blend, CullMode cull, string label, bool mirrored = false) =>
        Device.CreateRenderPipeline(new RenderPipelineDescriptor(layout, new ProgrammableStage(shader, PbrShader.VertexEntry))
        {
            Fragment = new ProgrammableStage(shader, PbrShader.FragmentEntry),
            ColorFormats = [ToneMapResolve.HdrFormat],
            DepthFormat = DepthFormat,
            Blend = blend,
            CullMode = cull,
            FrontFace = mirrored ? FrontFace.Clockwise : FrontFace.CounterClockwise,
            VertexBuffers = _litVertices,
            Label = label,
        });

    /// <summary>A depth-only pipeline for the shadow pass: no fragment stage and no color target, the depth bias of the pass, and no culling so that a caster open on one side still casts.</summary>
    private RenderPipelineHandle ShadowPipeline(PipelineLayoutHandle layout, ShaderModuleHandle shader, string label) =>
        Device.CreateRenderPipeline(new RenderPipelineDescriptor(layout, new ProgrammableStage(shader, ShadowShader.VertexEntry))
        {
            DepthFormat = ShadowFormat,
            DepthBias = ShadowDepthBias,
            VertexBuffers = _shadowVertices,
            Label = label,
        });

    /// <summary>
    /// A depth-only pipeline for the shadow pass with the fragment stage of an alpha-masked caster (ADR 0038): still no colour target and the same depth bias, but it reads the uv beside the position and runs
    /// <see cref="ShadowShader.MaskedFragmentEntry"/> to discard the fragments the lit shader discards.
    /// </summary>
    private RenderPipelineHandle MaskedShadowPipeline(PipelineLayoutHandle layout, ShaderModuleHandle shader, string label) =>
        Device.CreateRenderPipeline(new RenderPipelineDescriptor(layout, new ProgrammableStage(shader, ShadowShader.MaskedVertexEntry))
        {
            Fragment = new ProgrammableStage(shader, ShadowShader.MaskedFragmentEntry),
            DepthFormat = ShadowFormat,
            DepthBias = ShadowDepthBias,
            VertexBuffers = _shadowMaskedVertices,
            Label = label,
        });

    /// <summary>
    /// The shadow pipeline of a caster: the depth-only one for an opaque caster, and for an alpha-masked one a variant that samples the material, made the first time one is drawn (plain and deformed each have theirs, so a frame
    /// with no masked caster makes none).
    /// </summary>
    private RenderPipelineHandle ShadowCasterPipeline(bool deformed, bool masked)
    {
        if (!masked)
        {
            return deformed ? _skinPipelines!.Shadow : _shadowPipeline;
        }

        if (!deformed)
        {
            if (_shadowMaskedPipeline.Value == 0)
            {
                _shadowMaskedLayout = Device.CreatePipelineLayout(new PipelineLayoutDescriptor([_shadowLayout, _materialLayout], "mesh shadows masked"));
                _shadowMaskedPipeline = MaskedShadowPipeline(_shadowMaskedLayout, _shadowShader, "mesh shadows masked");
            }

            return _shadowMaskedPipeline;
        }

        var skin = _skinPipelines!;
        if (skin.ShadowMasked.Value == 0)
        {
            skin.ShadowMaskedLayout = Device.CreatePipelineLayout(new PipelineLayoutDescriptor([_shadowLayout, skin.Layout, _materialLayout], "mesh shadows skinned masked"));
            skin.ShadowMasked = MaskedShadowPipeline(skin.ShadowMaskedLayout, skin.ShadowShader, "mesh shadows skinned masked");
        }

        return skin.ShadowMasked;
    }

    /// <summary>
    /// The pipeline of a plain (not deformed) draw. A double-sided material has one that does not cull, made the first time one is drawn; a mirrored instance has the same four with the clockwise front face,
    /// so that its outside is still the front.
    /// </summary>
    private RenderPipelineHandle LitPipeline(bool blended, bool twoSided, bool mirrored)
    {
        if (mirrored)
        {
            ref var variant = ref _mirroredPipelines[(blended ? 1 : 0) | (twoSided ? 2 : 0)];
            if (variant.Value == 0)
            {
                variant = LitPipeline(_litPipelineLayout, _litShader, blended ? BlendMode.Alpha : BlendMode.Opaque, twoSided ? CullMode.None : CullMode.Back, $"meshes {(blended ? "blend" : "opaque")}{(twoSided ? " two sided" : string.Empty)} mirrored", mirrored: true);
            }

            return variant;
        }

        if (!twoSided)
        {
            return blended ? _blendPipeline : _opaquePipeline;
        }

        ref var slot = ref (blended ? ref _blendTwoSidedPipeline : ref _opaqueTwoSidedPipeline);
        if (slot.Value == 0)
        {
            slot = LitPipeline(_litPipelineLayout, _litShader, blended ? BlendMode.Alpha : BlendMode.Opaque, CullMode.None, blended ? "meshes blend two sided" : "meshes opaque two sided");
        }

        return slot;
    }

    /// <summary>The pipeline of a deformed draw, with the same two sided and mirrored variants as <see cref="LitPipeline(bool, bool, bool)"/>.</summary>
    private RenderPipelineHandle SkinnedLitPipeline(bool blended, bool twoSided, bool mirrored)
    {
        var skin = _skinPipelines!;
        if (mirrored)
        {
            ref var variant = ref skin.Mirrored[(blended ? 1 : 0) | (twoSided ? 2 : 0)];
            if (variant.Value == 0)
            {
                variant = LitPipeline(skin.LitLayout, skin.LitShader, blended ? BlendMode.Alpha : BlendMode.Opaque, twoSided ? CullMode.None : CullMode.Back, $"meshes skinned {(blended ? "blend" : "opaque")}{(twoSided ? " two sided" : string.Empty)} mirrored", mirrored: true);
            }

            return variant;
        }

        if (!twoSided)
        {
            return blended ? skin.Blend : skin.Opaque;
        }

        ref var slot = ref (blended ? ref skin.BlendTwoSided : ref skin.OpaqueTwoSided);
        if (slot.Value == 0)
        {
            slot = LitPipeline(skin.LitLayout, skin.LitShader, blended ? BlendMode.Alpha : BlendMode.Opaque, CullMode.None, blended ? "meshes skinned blend two sided" : "meshes skinned opaque two sided");
        }

        return slot;
    }

    /// <summary>Adds the ambient lights, takes the first directional light and the first point lights, writes the point lights to their buffer and returns the frame constants that do not depend on the camera.</summary>
    private FrameData CollectLights(ReadOnlySpan<MeshLight> lights)
    {
        var ambient = Vector3.Zero;
        var sun = false;
        var sunDirection = Vector3.UnitY;
        var sunColor = Vector3.Zero;
        var points = 0;
        _sunCasts = false;
        Array.Clear(_lightBytes);
        foreach (var light in lights)
        {
            switch (light.Kind)
            {
                case MeshLightKind.Ambient:
                    ambient += light.Color;
                    break;
                case MeshLightKind.Directional when !sun:
                    sun = true;
                    _sunCasts = light.CastsShadows;
                    sunDirection = -Vector3.Normalize(light.Direction);
                    sunColor = light.Color;
                    break;
                case MeshLightKind.Point when points < MaxPointLights:
                    var slot = _lightBytes.AsSpan(points * 32, 32);
                    MemoryMarshal.Write(slot[..16], new Vector4(light.Position, Math.Max(light.Range, 0.0001f)));
                    MemoryMarshal.Write(slot[16..], new Vector4(light.Color, 0));
                    points++;
                    break;
            }
        }

        Device.Queue.WriteBuffer(_lightBuffer, 0, _lightBytes);
        return new FrameData
        {
            Ambient = new Vector4(ambient, 0),
            SunDirection = new Vector4(sunDirection, sun ? 1 : 0),
            SunColor = new Vector4(sunColor, 0),
            Counts = new Vector4(points, 0, 0, 0),
        };
    }

    /// <summary>
    /// Decides whether the frame has a shadow pass: a directional light that casts shadows and at least one caster. The light's matrix looks along the light from just outside the sphere that bounds
    /// every caster and fits it exactly, so the same shadow map serves every camera.
    /// </summary>
    private bool FitShadow(ReadOnlySpan<MeshCandidate> meshes, in FrameData frame, out Matrix4x4 matrix, out int casters)
    {
        matrix = Matrix4x4.Identity;
        casters = 0;
        _shadowTexel = 0;
        if (frame.SunDirection.W < 0.5f || !_sunCasts)
        {
            return false;
        }

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        Span<Vector3> corners = stackalloc Vector3[8];
        for (var i = 0; i < meshes.Length; i++)
        {
            if ((meshes[i].Flags & MeshInstanceFlags.NoCastShadows) != 0 || meshes[i].Mesh.Submeshes.Count == 0)
            {
                continue;
            }

            MeshBatcher.WorldCorners(meshes[i], corners);
            foreach (var corner in corners)
            {
                min = Vector3.Min(min, corner);
                max = Vector3.Max(max, corner);
            }

            casters++;
        }

        if (casters == 0)
        {
            return false;
        }

        var center = (min + max) * 0.5f;
        var radius = Math.Max(Vector3.Distance(min, max) * 0.5f, 0.01f);
        var toLight = new Vector3(frame.SunDirection.X, frame.SunDirection.Y, frame.SunDirection.Z);
        var up = Math.Abs(toLight.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY;
        var eye = center + (toLight * radius * 1.1f);
        var view = Matrix4x4.CreateLookAt(eye, center, up);
        var projection = Matrix4x4.CreateOrthographicOffCenter(-radius, radius, -radius, radius, 0, radius * 2.2f);
        matrix = view * projection;
        _shadowTexel = radius * 2 / ShadowMapSize;
        return true;
    }

    private void WriteFrameSlot(int slot, in FrameData data)
    {
        MemoryMarshal.Write(_frameBytes, in data);
        Device.Queue.WriteBuffer(_frameBuffer, (ulong)(slot * FrameStride), _frameBytes);
    }

    private BindGroupHandle FrameGroup(TextureHandle shadowMap)
    {
        var key = (_frameBuffer, _objectBuffer, _lightBuffer, shadowMap);
        if (_frameGroup.Value != 0 && key == _frameGroupKey)
        {
            return _frameGroup;
        }

        DestroyIfSet(ref _frameGroup);
        _frameGroup = Device.CreateBindGroup(new BindGroupDescriptor(
            _frameLayout,
            [
                BindGroupEntry.ForBuffer(0, _frameBuffer, 0, FrameSize),
                BindGroupEntry.ForBuffer(1, _objectBuffer),
                BindGroupEntry.ForBuffer(2, _lightBuffer),
                BindGroupEntry.ForTexture(3, shadowMap),
            ],
            "mesh frame"));
        _frameGroupKey = key;
        return _frameGroup;
    }

    private BindGroupHandle ShadowGroup()
    {
        var key = (_frameBuffer, _objectBuffer);
        if (_shadowGroup.Value != 0 && key == _shadowGroupKey)
        {
            return _shadowGroup;
        }

        DestroyIfSet(ref _shadowGroup);
        _shadowGroup = Device.CreateBindGroup(new BindGroupDescriptor(
            _shadowLayout,
            [BindGroupEntry.ForBuffer(0, _frameBuffer, 0, LightMatrixSize), BindGroupEntry.ForBuffer(1, _objectBuffer)],
            "mesh shadow"));
        _shadowGroupKey = key;
        return _shadowGroup;
    }

    private BindGroupHandle MaterialGroup(MaterialAsset material)
    {
        if (_materialGroups.TryGetValue(material, out var existing))
        {
            existing.LastUsed = _frame;
            return existing.Group;
        }

        var flags = 0u;
        flags |= material.BaseColorTexture is not null ? 1u : 0;
        flags |= material.MetallicRoughnessTexture is not null ? 2u : 0;
        flags |= material.NormalTexture is not null ? 4u : 0;
        flags |= material.EmissiveTexture is not null ? 8u : 0;
        flags |= material.DoubleSided ? 16u : 0;
        flags |= material.AlphaMode == MaterialAlphaMode.Mask ? 32u : 0;
        flags |= material.AlphaMode == MaterialAlphaMode.Blend ? 64u : 0;
        flags |= material.OcclusionTexture is not null ? 128u : 0;
        var data = new MaterialData
        {
            BaseColor = material.BaseColor,
            Emissive = new Vector4(material.Emissive, material.NormalScale),
            Factors = new Vector4(material.Metallic, material.Roughness, material.AlphaCutoff, flags),
            Occlusion = new Vector4(material.OcclusionStrength, 0, 0, 0),
        };
        var buffer = Device.CreateBuffer(new BufferDescriptor(MaterialSize, BufferUsage.Uniform | BufferUsage.CopyDst, "mesh material"));
        Device.Queue.WriteBuffer(buffer, 0, MemoryMarshal.AsBytes(new ReadOnlySpan<MaterialData>(in data)));
        var group = Device.CreateBindGroup(new BindGroupDescriptor(
            _materialLayout,
            [
                BindGroupEntry.ForBuffer(0, buffer, 0, MaterialSize),
                BindGroupEntry.ForTexture(1, material.BaseColorTexture?.Texture ?? _whiteTexture),
                BindGroupEntry.ForTexture(2, material.MetallicRoughnessTexture?.Texture ?? _whiteTexture),
                BindGroupEntry.ForTexture(3, material.NormalTexture?.Texture ?? _whiteTexture),
                BindGroupEntry.ForTexture(4, material.EmissiveTexture?.Texture ?? _whiteTexture),
                BindGroupEntry.ForTexture(5, material.OcclusionTexture?.Texture ?? _whiteTexture),
                BindGroupEntry.ForSampler(6, SamplerFor(material.BaseColorWrap)),
                BindGroupEntry.ForSampler(7, SamplerFor(material.MetallicRoughnessWrap)),
                BindGroupEntry.ForSampler(8, SamplerFor(material.NormalWrap)),
                BindGroupEntry.ForSampler(9, SamplerFor(material.EmissiveWrap)),
                BindGroupEntry.ForSampler(10, SamplerFor(material.OcclusionWrap)),
            ],
            "mesh material"));
        _materialGroups.Add(material, new CachedMaterial(buffer, group) { LastUsed = _frame });
        return group;
    }

    // One sampler for each pair of wrap modes a material has asked for, made the first time one does: a material names its wrap modes, and a texture is read with them (ADR 0036).
    private SamplerHandle SamplerFor(TextureWrap wrap)
    {
        if (!_samplers.TryGetValue(wrap, out var sampler))
        {
            sampler = CreateSampler(wrap);
            _samplers.Add(wrap, sampler);
        }

        return sampler;
    }

    private SamplerHandle CreateSampler(TextureWrap wrap) => Device.CreateSampler(new SamplerDescriptor
    {
        MagFilter = FilterMode.Linear,
        MinFilter = FilterMode.Linear,
        MipmapFilter = FilterMode.Linear,
        AddressModeU = wrap.U,
        AddressModeV = wrap.V,
        Label = "mesh material",
    });

    private void EvictUnusedSkins()
    {
        _staleSkins.Clear();
        foreach (var (skin, cached) in _skins)
        {
            if (_frame - cached.LastUsed > UnusedFramesBeforeEviction)
            {
                _staleSkins.Add(skin);
            }
        }

        foreach (var skin in _staleSkins)
        {
            _skins[skin].Destroy(Device);
            _skins.Remove(skin);
        }
    }

    private void EvictUnusedMaterialGroups()
    {
        List<MaterialAsset>? stale = null;
        foreach (var (material, group) in _materialGroups)
        {
            if (_frame - group.LastUsed > UnusedFramesBeforeEviction)
            {
                (stale ??= []).Add(material);
            }
        }

        if (stale is null)
        {
            return;
        }

        foreach (var material in stale)
        {
            _materialGroups[material].Destroy(Device);
            _materialGroups.Remove(material);
        }
    }

    private void EnsureFrameBuffer(int slots)
    {
        if (slots <= _frameCapacity && _frameBuffer.Value != 0)
        {
            return;
        }

        var capacity = Math.Max(4, Math.Max(slots, _frameCapacity * 2));
        DestroyIfSet(ref _frameBuffer);
        _frameBuffer = Device.CreateBuffer(new BufferDescriptor((ulong)(capacity * FrameStride), BufferUsage.Uniform | BufferUsage.CopyDst, "mesh frames"));
        _frameCapacity = capacity;
    }

    private void EnsureObjectBuffer(int objects)
    {
        if (objects <= _objectCapacity && _objectBuffer.Value != 0)
        {
            return;
        }

        var capacity = Math.Max(16, Math.Max(objects, _objectCapacity * 2));
        DestroyIfSet(ref _objectBuffer);
        _objectBuffer = Device.CreateBuffer(new BufferDescriptor((ulong)capacity * ObjectData.Size, BufferUsage.Storage | BufferUsage.CopyDst, "mesh objects"));
        _objectCapacity = capacity;
    }

    private void DestroyIfSet(ref BindGroupHandle handle)
    {
        if (handle.Value != 0)
        {
            Device.Destroy(handle);
            handle = default;
        }
    }

    private void DestroyIfSet(ref BufferHandle handle)
    {
        if (handle.Value != 0)
        {
            Device.Destroy(handle);
            handle = default;
        }
    }

    private void DestroyIfSet(ref RenderPipelineHandle handle)
    {
        if (handle.Value != 0)
        {
            Device.Destroy(handle);
            handle = default;
        }
    }

    private readonly record struct Pass(int Camera, MeshCameraView View, int FirstDraw, int OpaqueCount, int BlendedCount);

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectData
    {
        public const int Size = 144;

        public Matrix4x4 Model;
        public Matrix4x4 Normal;
        public Vector4 Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameData
    {
        public Matrix4x4 ViewProjection;
        public Matrix4x4 SunViewProjection;
        public Vector4 Camera;
        public Vector4 Viewport;
        public Vector4 Ambient;
        public Vector4 SunDirection;
        public Vector4 SunColor;
        public Vector4 Shadow;
        public Vector4 Counts;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MaterialData
    {
        public Vector4 BaseColor;
        public Vector4 Emissive;
        public Vector4 Factors;
        public Vector4 Occlusion;
    }

    /// <summary>A skin's data on the GPU: its storage buffer, the bind group that pairs it with the frame's palette buffer, and the highest joint any influence of weight above 0 names.</summary>
    private sealed class CachedSkin(BufferHandle buffer, int maxJoint)
    {
        public readonly BufferHandle Buffer = buffer;

        public readonly int MaxJoint = maxJoint;

        public BindGroupHandle Group;

        public BufferHandle GroupFrameBuffer;

        public long LastUsed;

        public void Destroy(Device device)
        {
            if (Group.Value != 0)
            {
                device.Destroy(Group);
                Group = default;
            }

            device.Destroy(Buffer);
        }
    }

    /// <summary>The pipelines and layouts of the skinned variants, made the first time a deformed mesh is drawn.</summary>
    private sealed class SkinPipelines(
        BindGroupLayoutHandle layout,
        PipelineLayoutHandle litLayout,
        PipelineLayoutHandle shadowLayout,
        ShaderModuleHandle litShader,
        ShaderModuleHandle shadowShader,
        RenderPipelineHandle opaque,
        RenderPipelineHandle blend,
        RenderPipelineHandle shadow)
    {
        public BindGroupLayoutHandle Layout { get; } = layout;

        public RenderPipelineHandle Opaque { get; } = opaque;

        public RenderPipelineHandle Blend { get; } = blend;

        public RenderPipelineHandle Shadow { get; } = shadow;

        public PipelineLayoutHandle LitLayout => litLayout;

        public ShaderModuleHandle LitShader => litShader;

        public ShaderModuleHandle ShadowShader => shadowShader;

        /// <summary>The shadow pipeline of an alpha-masked deformed caster and its layout, made the first time one is drawn; the handle's value is 0 until then.</summary>
        public RenderPipelineHandle ShadowMasked;

        public PipelineLayoutHandle ShadowMaskedLayout;

        /// <summary>The variants for double-sided materials, made the first time one is drawn; the handle's value is 0 until then.</summary>
        public RenderPipelineHandle OpaqueTwoSided;

        public RenderPipelineHandle BlendTwoSided;

        /// <summary>The variants for mirrored instances, by (blended ? 1 : 0) | (two sided ? 2 : 0), made the first time one is drawn; a handle's value is 0 until then.</summary>
        public readonly RenderPipelineHandle[] Mirrored = new RenderPipelineHandle[4];

        public void Destroy(Device device)
        {
            for (var i = 0; i < Mirrored.Length; i++)
            {
                if (Mirrored[i].Value != 0)
                {
                    device.Destroy(Mirrored[i]);
                }
            }

            device.Destroy(Opaque);
            device.Destroy(Blend);
            if (OpaqueTwoSided.Value != 0)
            {
                device.Destroy(OpaqueTwoSided);
            }

            if (BlendTwoSided.Value != 0)
            {
                device.Destroy(BlendTwoSided);
            }

            device.Destroy(Shadow);
            if (ShadowMasked.Value != 0)
            {
                device.Destroy(ShadowMasked);
                device.Destroy(ShadowMaskedLayout);
            }

            device.Destroy(litShader);
            device.Destroy(shadowShader);
            device.Destroy(litLayout);
            device.Destroy(shadowLayout);
            device.Destroy(Layout);
        }
    }

    private sealed class CachedMaterial(BufferHandle buffer, BindGroupHandle group)
    {
        public BindGroupHandle Group { get; } = group;

        public long LastUsed { get; set; }

        public void Destroy(Device device)
        {
            device.Destroy(Group);
            device.Destroy(buffer);
        }
    }
}
