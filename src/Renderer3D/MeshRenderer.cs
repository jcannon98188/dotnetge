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
/// <param name="Passes">The render passes: the shadow pass if there was one, and one per camera that had something to draw or clear.</param>
/// <param name="Draws">The draw calls made for cameras, over all cameras.</param>
/// <param name="ShadowDraws">The draw calls of the shadow pass.</param>
[UnstableApi]
public readonly record struct MeshRenderStats(int Passes, int Draws, int ShadowDraws);

/// <summary>
/// The 3D Renderer (ADR 0010): it draws the mesh instances of a frame through the RHI with a forward metallic-roughness PBR shader. When the frame has a directional light that casts shadows, it
/// first draws the casters' depth from the light into a shadow map rented from the Graphics Service's <see cref="TransientTexturePool"/>, one map for the frame, fitted to the casters' bounds. For
/// each camera, in increasing <see cref="Camera.Order"/>, it then records one render pass that clears the target to the camera's colour when the camera clears and covers the whole target
/// (otherwise it keeps what is there), clears depth, and draws the camera's opaque and alpha-masked draws grouped by material and then its blended draws far to near. All the objects of a frame
/// go through one storage buffer and each camera's constants through one uniform buffer at its own dynamic offset; materials are bound by bind groups kept between frames. Culling of back faces is
/// the lit shader's: the RHI has no cull mode, so a back face of a surface that is not double sided is discarded in the fragment stage. The renderer owns its GPU objects and frees them in
/// <see cref="Dispose"/>.
/// </summary>
[UnstableApi]
public sealed class MeshRenderer : IDisposable
{
    /// <summary>The most point lights a frame lights with.</summary>
    public const int MaxPointLights = 8;

    private const int FrameStride = 256;
    private const int FrameSize = 240;
    private const int LightMatrixSize = 64;
    private const int MaterialSize = 48;
    private const int LightBufferSize = MaxPointLights * 32;
    private const int UnusedFramesBeforeEviction = 120;
    private const TextureFormat DepthFormat = TextureFormat.Depth32Float;
    private const TextureFormat ShadowFormat = TextureFormat.R32Float;

    // The constants of the shadow test, in the terms of the light's own depth (0 to 1 over the fitted range) and of world units: a constant offset, an offset that grows as the surface
    // turns from the light, and how far along its normal the lit point is moved, in shadow-map texels, which grows the same way.
    private const float ShadowConstantBias = 0.0004f;
    private const float ShadowSlopeBias = 0.0015f;
    private const float ShadowNormalOffsetTexels = 1.5f;

    private readonly TransientTexturePool _pool;
    private readonly MeshBatcher _batcher = new();
    private readonly BindGroupLayoutHandle _frameLayout;
    private readonly BindGroupLayoutHandle _materialLayout;
    private readonly BindGroupLayoutHandle _shadowLayout;
    private readonly PipelineLayoutHandle _litPipelineLayout;
    private readonly PipelineLayoutHandle _shadowPipelineLayout;
    private readonly ShaderModuleHandle _litShader;
    private readonly ShaderModuleHandle _shadowShader;
    private readonly RenderPipelineHandle _opaquePipeline;
    private readonly RenderPipelineHandle _blendPipeline;
    private readonly RenderPipelineHandle _shadowPipeline;
    private readonly TextureHandle _whiteTexture;
    private readonly TextureHandle _noShadowTexture;
    private readonly SamplerHandle _sampler;
    private readonly Dictionary<MaterialAsset, CachedMaterial> _materialGroups = new(ReferenceEqualityComparer.Instance);
    private readonly List<MeshCameraInput> _sortedCameras = [];
    private readonly List<Pass> _passes = [];
    private readonly List<MeshDraw> _draws = [];
    private readonly byte[] _frameBytes = new byte[FrameSize];
    private readonly byte[] _lightBytes = new byte[LightBufferSize];
    private ObjectData[] _objects = new ObjectData[64];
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
    /// Makes a renderer that draws into targets of <paramref name="targetFormat"/>, with the modules of <see cref="PbrShader"/> and <see cref="ShadowShader"/> in whatever format this Device's
    /// Backend takes. <paramref name="pool"/> is where the depth buffer and the shadow map are rented from; the renderer gives them back before <see cref="Record"/> returns.
    /// </summary>
    public MeshRenderer(Device device, ShaderModuleDescriptor pbrShader, ShaderModuleDescriptor shadowShader, TextureFormat targetFormat, TransientTexturePool pool, uint shadowMapSize = 2048)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(pbrShader);
        ArgumentNullException.ThrowIfNull(shadowShader);
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentOutOfRangeException.ThrowIfZero(shadowMapSize);
        Device = device;
        TargetFormat = targetFormat;
        ShadowMapSize = shadowMapSize;
        _pool = pool;
        _frameLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Vertex | ShaderStage.Fragment, BindingKind.UniformBuffer, HasDynamicOffset: true, MinBindingSize: FrameSize),
            new BindGroupLayoutEntry(1, ShaderStage.Vertex, BindingKind.ReadOnlyStorageBuffer),
            new BindGroupLayoutEntry(2, ShaderStage.Fragment, BindingKind.ReadOnlyStorageBuffer),
            new BindGroupLayoutEntry(3, ShaderStage.Fragment, BindingKind.SampledTexture),
        ],
            "mesh frame"));
        _materialLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.UniformBuffer, MinBindingSize: MaterialSize),
            new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(2, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(3, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(4, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(5, ShaderStage.Fragment, BindingKind.Sampler),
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
        VertexBufferLayout[] lit =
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
        VertexBufferLayout[] shadow = [new VertexBufferLayout(MeshAsset.VertexStride, [new VertexAttribute(VertexFormat.Float32x3, MeshAsset.PositionOffset, 0)])];
        _opaquePipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(_litPipelineLayout, new ProgrammableStage(_litShader, PbrShader.VertexEntry))
        {
            Fragment = new ProgrammableStage(_litShader, PbrShader.FragmentEntry),
            ColorFormats = [targetFormat],
            DepthFormat = DepthFormat,
            Blend = BlendMode.Opaque,
            VertexBuffers = lit,
            Label = "meshes opaque",
        });
        _blendPipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(_litPipelineLayout, new ProgrammableStage(_litShader, PbrShader.VertexEntry))
        {
            Fragment = new ProgrammableStage(_litShader, PbrShader.FragmentEntry),
            ColorFormats = [targetFormat],
            DepthFormat = DepthFormat,
            Blend = BlendMode.Alpha,
            VertexBuffers = lit,
            Label = "meshes blend",
        });
        _shadowPipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(_shadowPipelineLayout, new ProgrammableStage(_shadowShader, ShadowShader.VertexEntry))
        {
            Fragment = new ProgrammableStage(_shadowShader, ShadowShader.FragmentEntry),
            ColorFormats = [ShadowFormat],
            DepthFormat = DepthFormat,
            Blend = BlendMode.Opaque,
            VertexBuffers = shadow,
            Label = "mesh shadows",
        });
        _sampler = device.CreateSampler(new SamplerDescriptor
        {
            MagFilter = FilterMode.Linear,
            MinFilter = FilterMode.Linear,
            MipmapFilter = FilterMode.Linear,
            AddressModeU = AddressMode.Repeat,
            AddressModeV = AddressMode.Repeat,
            Label = "mesh material",
        });
        _whiteTexture = device.CreateTexture(new TextureDescriptor(1, 1, TextureFormat.Rgba8Unorm, TextureUsage.TextureBinding | TextureUsage.CopyDst, Label: "mesh white"));
        device.Queue.WriteTexture(_whiteTexture, new TextureWriteRegion(0, 0, 0, 1, 1, 4), new byte[] { 255, 255, 255, 255 });
        _noShadowTexture = device.CreateTexture(new TextureDescriptor(1, 1, ShadowFormat, TextureUsage.TextureBinding | TextureUsage.CopyDst, Label: "mesh no shadow"));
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
    /// Records the draw of <paramref name="meshes"/> lit by <paramref name="lights"/> as seen by <paramref name="cameras"/> into <paramref name="encoder"/>, and the Queue writes that feed it. The
    /// caller finishes and submits the encoder. A camera with an empty viewport is skipped; a camera with a part of the target as its viewport draws only there, but does not clear (the RHI has no
    /// scissor, so a partial clear cannot be made).
    /// </summary>
    public MeshRenderStats Record(CommandEncoder encoder, in MeshRenderTarget target, ReadOnlySpan<MeshCameraInput> cameras, ReadOnlySpan<MeshCandidate> meshes, ReadOnlySpan<MeshLight> lights)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _frame++;

        _sortedCameras.Clear();
        foreach (var camera in cameras)
        {
            if (camera.Camera.ViewportWidth > 0 && camera.Camera.ViewportHeight > 0)
            {
                _sortedCameras.Add(camera);
            }
        }

        // Insertion sort keeps equal orders in the order given and allocates nothing; cameras are few.
        for (var i = 1; i < _sortedCameras.Count; i++)
        {
            var item = _sortedCameras[i];
            var j = i - 1;
            while (j >= 0 && Compare(_sortedCameras[j], item) > 0)
            {
                _sortedCameras[j + 1] = _sortedCameras[j];
                j--;
            }

            _sortedCameras[j + 1] = item;
        }

        // What every camera and the shadow pass share: the objects, the lights and the light's view of the casters.
        WriteObjects(meshes);
        var frame = CollectLights(lights);
        var shadow = FitShadow(meshes, frame, out var shadowMatrix, out var casterCount);
        EnsureFrameBuffer(_sortedCameras.Count + 1);
        EnsureObjectBuffer(meshes.Length);

        TextureHandle shadowMap = default;
        TextureHandle shadowDepth = default;
        var passes = 0;
        var shadowDraws = 0;
        if (shadow)
        {
            shadowMap = _pool.Rent(ShadowMapSize, ShadowMapSize, ShadowFormat, TextureUsage.RenderAttachment | TextureUsage.TextureBinding, "mesh shadow map");
            shadowDepth = _pool.Rent(ShadowMapSize, ShadowMapSize, DepthFormat, TextureUsage.RenderAttachment, "mesh shadow depth");
            WriteFrameSlot(_sortedCameras.Count, default(FrameData) with { ViewProjection = shadowMatrix });
            var pass = encoder.BeginRenderPass(new RenderPassDescriptor(
                [new RenderPassColorAttachment(shadowMap, LoadOp.Clear, StoreOp.Store, new Color(1, 0, 0, 1))],
                new RenderPassDepthAttachment(shadowDepth, LoadOp.Clear, StoreOp.Discard),
                "mesh shadows"));
            passes++;
            pass.SetPipeline(_shadowPipeline);
            pass.SetBindGroup(0, ShadowGroup(), [(uint)(_sortedCameras.Count * FrameStride)]);
            BufferHandle lastVertices = default;
            for (var i = 0; i < meshes.Length; i++)
            {
                ref readonly var candidate = ref meshes[i];
                if ((candidate.Flags & MeshInstanceFlags.NoCastShadows) != 0)
                {
                    continue;
                }

                var mesh = candidate.Mesh;
                if (mesh.VertexBuffer != lastVertices)
                {
                    pass.SetVertexBuffer(0, mesh.VertexBuffer);
                    pass.SetIndexBuffer(mesh.IndexBuffer, mesh.IndexFormat);
                    lastVertices = mesh.VertexBuffer;
                }

                foreach (var submesh in mesh.Submeshes)
                {
                    if (submesh.IndexCount > 0)
                    {
                        pass.DrawIndexed((uint)submesh.IndexCount, 1, (uint)submesh.FirstIndex, 0, (uint)i);
                        shadowDraws++;
                    }
                }
            }

            pass.End();
        }

        // The camera passes. The depth buffer is rented once and cleared by each pass.
        TextureHandle depth = default;
        var drawn = 0;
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

            if (depth.Value == 0)
            {
                depth = _pool.Rent(target.Width, target.Height, DepthFormat, TextureUsage.RenderAttachment, "mesh depth");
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
            var clearColor = new Color(camera.ClearColor.X, camera.ClearColor.Y, camera.ClearColor.Z, camera.ClearColor.W);
            var encoderPass = encoder.BeginRenderPass(new RenderPassDescriptor(
                [new RenderPassColorAttachment(target.Texture, clears ? LoadOp.Clear : LoadOp.Load, StoreOp.Store, clearColor)],
                new RenderPassDepthAttachment(depth, LoadOp.Clear, StoreOp.Discard),
                "meshes"));
            passes++;
            if (count > 0)
            {
                encoderPass.SetPipeline(_opaquePipeline);
                encoderPass.SetBindGroup(0, FrameGroup(shadow ? shadowMap : _noShadowTexture), [(uint)(pass.Camera * FrameStride)]);
                BufferHandle lastVertices = default;
                MaterialAsset? lastMaterial = null;
                var blendBound = false;
                for (var d = 0; d < count; d++)
                {
                    var draw = _draws[pass.FirstDraw + d];
                    if (draw.Blended && !blendBound)
                    {
                        encoderPass.SetPipeline(_blendPipeline);
                        blendBound = true;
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

                    var submesh = mesh.Submeshes[draw.Submesh];
                    encoderPass.DrawIndexed((uint)submesh.IndexCount, 1, (uint)submesh.FirstIndex, 0, (uint)draw.Candidate);
                    drawn++;
                }
            }

            encoderPass.End();
        }

        if (shadow)
        {
            _pool.Return(shadowMap);
            _pool.Return(shadowDepth);
        }

        if (depth.Value != 0)
        {
            _pool.Return(depth);
        }

        EvictUnusedMaterialGroups();
        return new MeshRenderStats(passes, drawn, shadowDraws);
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
        DestroyIfSet(ref _frameGroup);
        DestroyIfSet(ref _shadowGroup);
        DestroyIfSet(ref _frameBuffer);
        DestroyIfSet(ref _objectBuffer);
        DestroyIfSet(ref _lightBuffer);
        Device.Destroy(_opaquePipeline);
        Device.Destroy(_blendPipeline);
        Device.Destroy(_shadowPipeline);
        Device.Destroy(_litShader);
        Device.Destroy(_shadowShader);
        Device.Destroy(_litPipelineLayout);
        Device.Destroy(_shadowPipelineLayout);
        Device.Destroy(_frameLayout);
        Device.Destroy(_materialLayout);
        Device.Destroy(_shadowLayout);
        Device.Destroy(_sampler);
        Device.Destroy(_whiteTexture);
        Device.Destroy(_noShadowTexture);
    }

    private static int Compare(in MeshCameraInput a, in MeshCameraInput b)
    {
        var order = a.Camera.Order.CompareTo(b.Camera.Order);
        return order != 0 ? order : a.Entity.CompareTo(b.Entity);
    }

    private void WriteObjects(ReadOnlySpan<MeshCandidate> meshes)
    {
        if (_objects.Length < meshes.Length)
        {
            Array.Resize(ref _objects, Math.Max(meshes.Length, _objects.Length * 2));
        }

        for (var i = 0; i < meshes.Length; i++)
        {
            var model = meshes[i].World;
            _objects[i] = new ObjectData
            {
                Model = model,
                Normal = Matrix4x4.Invert(model, out var inverse) ? Matrix4x4.Transpose(inverse) : model,
                Flags = new Vector4((meshes[i].Flags & MeshInstanceFlags.NoReceiveShadows) == 0 ? 1 : 0, 0, 0, 0),
            };
        }

        EnsureObjectBuffer(meshes.Length);
        if (meshes.Length > 0)
        {
            Device.Queue.WriteBuffer(_objectBuffer, 0, MemoryMarshal.AsBytes(_objects.AsSpan(0, meshes.Length)));
        }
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
        var data = new MaterialData
        {
            BaseColor = material.BaseColor,
            Emissive = new Vector4(material.Emissive, material.NormalScale),
            Factors = new Vector4(material.Metallic, material.Roughness, material.AlphaCutoff, flags),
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
                BindGroupEntry.ForSampler(5, _sampler),
            ],
            "mesh material"));
        _materialGroups.Add(material, new CachedMaterial(buffer, group) { LastUsed = _frame });
        return group;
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
