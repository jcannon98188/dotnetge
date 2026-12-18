using System;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Rhi;

namespace DotNetGE.Renderer3D;

/// <summary>
/// The tone-mapping resolve of the <see cref="MeshRenderer"/> (ADR 0036): the pipeline that draws one triangle over the presentation target reading the floating-point target a camera's meshes were drawn
/// into, and the exposure of each camera of the frame, kept in one uniform buffer at a dynamic offset per camera. The bind group over the buffer and the floating-point target is kept while both are
/// the same, which they are from frame to frame because the target comes from the transient-texture pool.
/// </summary>
internal sealed class ToneMapResolve : IDisposable
{
    /// <summary>The format of the target the lit pass draws into: 16-bit floating point reaches far above 1 and is filterable and renderable on every Backend.</summary>
    public const TextureFormat HdrFormat = TextureFormat.Rgba16Float;

    private const int Stride = 256;
    private const int ConstantsSize = 16;

    private readonly Device _device;
    private readonly BindGroupLayoutHandle _layout;
    private readonly PipelineLayoutHandle _pipelineLayout;
    private readonly ShaderModuleHandle _shader;
    private readonly RenderPipelineHandle _pipeline;
    private readonly byte[] _bytes = new byte[ConstantsSize];
    private BufferHandle _buffer;
    private BindGroupHandle _group;
    private (BufferHandle Buffer, TextureHandle Hdr) _groupKey;
    private int _capacity;

    public ToneMapResolve(Device device, ShaderModuleDescriptor shader, TextureFormat targetFormat)
    {
        _device = device;
        _layout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.UniformBuffer, HasDynamicOffset: true, MinBindingSize: ConstantsSize),
            new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.SampledTexture),
        ],
            "mesh tone map"));
        _pipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([_layout], "mesh tone map"));
        _shader = device.CreateShaderModule(shader);
        _pipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(_pipelineLayout, new ProgrammableStage(_shader, ToneMapShader.VertexEntry))
        {
            Fragment = new ProgrammableStage(_shader, ToneMapShader.FragmentEntry),
            ColorFormats = [targetFormat],
            Blend = BlendMode.Premultiplied,
            Label = "mesh tone map",
        });
    }

    /// <summary>Makes room for the exposure of <paramref name="cameras"/> cameras.</summary>
    public void EnsureCameras(int cameras)
    {
        if (cameras <= _capacity && _buffer.Value != 0)
        {
            return;
        }

        var capacity = Math.Max(4, Math.Max(cameras, _capacity * 2));
        DestroyIfSet(ref _group);
        DestroyIfSet(ref _buffer);
        _buffer = _device.CreateBuffer(new BufferDescriptor((ulong)(capacity * Stride), BufferUsage.Uniform | BufferUsage.CopyDst, "mesh tone map exposure"));
        _capacity = capacity;
    }

    /// <summary>Writes the exposure of the camera in slot <paramref name="slot"/>: the multiplier that <paramref name="stops"/> stops stand for (see <see cref="DotNetGE.Graphics.Camera.ExposureStops"/>).</summary>
    public void WriteExposure(int slot, float stops)
    {
        var multiplier = float.IsFinite(stops) ? MathF.Pow(2, stops) : 1f;
        MemoryMarshal.Write(_bytes, new Vector4(multiplier, 0, 0, 0));
        _device.Queue.WriteBuffer(_buffer, (ulong)(slot * Stride), _bytes);
    }

    /// <summary>Records the resolve of <paramref name="hdr"/> into <paramref name="pass"/>, whose color attachment is the presentation target, with the exposure of slot <paramref name="slot"/>.</summary>
    public void Draw(RenderPassEncoder pass, TextureHandle hdr, int slot)
    {
        var key = (_buffer, hdr);
        if (_group.Value == 0 || key != _groupKey)
        {
            DestroyIfSet(ref _group);
            _group = _device.CreateBindGroup(new BindGroupDescriptor(
                _layout,
                [BindGroupEntry.ForBuffer(0, _buffer, 0, ConstantsSize), BindGroupEntry.ForTexture(1, hdr)],
                "mesh tone map"));
            _groupKey = key;
        }

        pass.SetPipeline(_pipeline);
        pass.SetBindGroup(0, _group, [(uint)(slot * Stride)]);
        pass.Draw(3);
    }

    public void Dispose()
    {
        DestroyIfSet(ref _group);
        DestroyIfSet(ref _buffer);
        _device.Destroy(_pipeline);
        _device.Destroy(_shader);
        _device.Destroy(_pipelineLayout);
        _device.Destroy(_layout);
    }

    private void DestroyIfSet(ref BindGroupHandle handle)
    {
        if (handle.Value != 0)
        {
            _device.Destroy(handle);
            handle = default;
        }
    }

    private void DestroyIfSet(ref BufferHandle handle)
    {
        if (handle.Value != 0)
        {
            _device.Destroy(handle);
            handle = default;
        }
    }
}
