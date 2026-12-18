using System;
using System.Collections.Generic;
using System.Threading;

namespace DotNetGE.Rhi;

/// <summary>What the Device remembers about a pipeline layout: its bind group layouts, resolved at creation.</summary>
internal sealed record PipelineLayoutInfo(PipelineLayoutDescriptor Descriptor, IReadOnlyList<BindGroupLayoutDescriptor> Layouts);

/// <summary>What the Device remembers about a bind group: its layout, resolved at creation.</summary>
internal sealed record BindGroupInfo(BindGroupDescriptor Descriptor, BindGroupLayoutDescriptor Layout);

/// <summary>What the Device remembers about a render pipeline.</summary>
internal sealed record RenderPipelineInfo(RenderPipelineDescriptor Descriptor, PipelineLayoutInfo Layout);

/// <summary>What the Device remembers about a compute pipeline.</summary>
internal sealed record ComputePipelineInfo(ComputePipelineDescriptor Descriptor, PipelineLayoutInfo Layout);

/// <summary>
/// The RHI's one GPU device (ADR 0008): the single object Systems reach through the Graphics Service. It allocates 64-bit generational
/// handles, defers real destruction until no in-flight Frame can use a resource, hands out single-use <see cref="CommandEncoder"/>s,
/// runs the managed validation layer and drives one <see cref="IBackend"/>. The API is non-generic over the Backend.
/// </summary>
/// <remarks>
/// Resource creation and destruction and <see cref="Queue"/> calls are thread-safe and serialised, in call order. Each Command Encoder is used by
/// one thread at a time, so Render Systems may record encoders in parallel. <see cref="EndFrame"/> belongs to the Graphics Service.
/// </remarks>
public sealed partial class Device
{
    private readonly Lock _gate = new();
    private readonly IBackend _backend;
    private readonly bool _validate;
    private readonly Action<ValidationDiagnostic>? _sink;
    private readonly List<ValidationDiagnostic> _diagnostics = [];
    private readonly List<(IResourceTable Table, ulong Value, ulong Frame)> _destroyed = [];

    internal readonly ResourceTable<BufferDescriptor> Buffers;
    internal readonly ResourceTable<TextureDescriptor> Textures;
    internal readonly ResourceTable<SamplerDescriptor> Samplers;
    internal readonly ResourceTable<ShaderModuleDescriptor> ShaderModules;
    internal readonly ResourceTable<BindGroupLayoutDescriptor> BindGroupLayouts;
    internal readonly ResourceTable<PipelineLayoutInfo> PipelineLayouts;
    internal readonly ResourceTable<BindGroupInfo> BindGroups;
    internal readonly ResourceTable<RenderPipelineInfo> RenderPipelines;
    internal readonly ResourceTable<ComputePipelineInfo> ComputePipelines;

    /// <summary>Creates the Device over a Backend. Public construction goes through <see cref="DeviceFactory"/>, which is Unstable because it names the Backend SPI.</summary>
    internal Device(IBackend backend, DeviceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        options ??= new DeviceOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(options.FramesInFlight, 1);
        _backend = backend;
        _validate = options.Validation;
        _sink = options.DiagnosticSink;
        FramesInFlight = options.FramesInFlight;
        Queue = new Queue(this);

        Buffers = new("buffer", v => backend.DestroyBuffer(new BufferHandle(v)));
        Textures = new("texture", v => backend.DestroyTexture(new TextureHandle(v)));
        Samplers = new("sampler", v => backend.DestroySampler(new SamplerHandle(v)));
        ShaderModules = new("shader module", v => backend.DestroyShaderModule(new ShaderModuleHandle(v)));
        BindGroupLayouts = new("bind group layout", v => backend.DestroyBindGroupLayout(new BindGroupLayoutHandle(v)));
        PipelineLayouts = new("pipeline layout", v => backend.DestroyPipelineLayout(new PipelineLayoutHandle(v)));
        BindGroups = new("bind group", v => backend.DestroyBindGroup(new BindGroupHandle(v)));
        RenderPipelines = new("render pipeline", v => backend.DestroyRenderPipeline(new RenderPipelineHandle(v)));
        ComputePipelines = new("compute pipeline", v => backend.DestroyComputePipeline(new ComputePipelineHandle(v)));
    }

    /// <summary>The limits the Device was created with: what code can rely on, identical on every adapter (ADR 0022).</summary>
    public Limits Limits => _backend.Capabilities.Limits;

    /// <summary>The names of the optional Features the Backend advertises.</summary>
    public IReadOnlyList<string> Features => _backend.Capabilities.Features;

    /// <summary>The Backend's short name.</summary>
    public string BackendName => _backend.Name;

    /// <summary>How many Frames a destroyed resource waits before real destruction.</summary>
    public int FramesInFlight { get; }

    /// <summary>The number of the Frame being recorded, from 0. <see cref="EndFrame"/> advances it.</summary>
    public ulong FrameIndex { get; private set; }

    /// <summary>The Queue: writes and submission.</summary>
    public Queue Queue { get; }

    internal bool Validating => _validate;

    internal IBackend Backend => _backend;

    internal Lock Gate => _gate;

    /// <summary>Creates a buffer. An invalid descriptor is reported and yields the null handle.</summary>
    public BufferHandle CreateBuffer(BufferDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        lock (_gate)
        {
            if (_validate && !ValidateBuffer(descriptor))
            {
                return default;
            }

            var handle = new BufferHandle(Buffers.Allocate(descriptor));
            _backend.CreateBuffer(handle, descriptor);
            return handle;
        }
    }

    /// <summary>Creates a texture. An invalid descriptor is reported and yields the null handle.</summary>
    public TextureHandle CreateTexture(TextureDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        lock (_gate)
        {
            if (_validate && !ValidateTexture(descriptor))
            {
                return default;
            }

            var handle = new TextureHandle(Textures.Allocate(descriptor));
            _backend.CreateTexture(handle, descriptor);
            return handle;
        }
    }

    /// <summary>Creates a sampler.</summary>
    public SamplerHandle CreateSampler(SamplerDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        lock (_gate)
        {
            if (_validate && !ValidateSampler(descriptor))
            {
                return default;
            }

            var handle = new SamplerHandle(Samplers.Allocate(descriptor));
            _backend.CreateSampler(handle, descriptor);
            return handle;
        }
    }

    /// <summary>Creates a shader module from a precompiled blob. The RHI never compiles shaders.</summary>
    public ShaderModuleHandle CreateShaderModule(ShaderModuleDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        lock (_gate)
        {
            if (_validate && !ValidateShaderModule(descriptor))
            {
                return default;
            }

            var handle = new ShaderModuleHandle(ShaderModules.Allocate(descriptor));
            _backend.CreateShaderModule(handle, descriptor);
            return handle;
        }
    }

    /// <summary>Creates a bind group layout.</summary>
    public BindGroupLayoutHandle CreateBindGroupLayout(BindGroupLayoutDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        lock (_gate)
        {
            if (_validate && !ValidateBindGroupLayout(descriptor))
            {
                return default;
            }

            var handle = new BindGroupLayoutHandle(BindGroupLayouts.Allocate(descriptor));
            _backend.CreateBindGroupLayout(handle, descriptor);
            return handle;
        }
    }

    /// <summary>Creates a pipeline layout from bind group layouts.</summary>
    public PipelineLayoutHandle CreatePipelineLayout(PipelineLayoutDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        lock (_gate)
        {
            var layouts = new List<BindGroupLayoutDescriptor>();
            if (_validate && !ValidatePipelineLayout(descriptor, layouts))
            {
                return default;
            }

            if (!_validate)
            {
                foreach (var layout in descriptor.BindGroupLayouts)
                {
                    BindGroupLayouts.Find(layout.Value, out var info);
                    layouts.Add(info ?? new BindGroupLayoutDescriptor([]));
                }
            }

            var handle = new PipelineLayoutHandle(PipelineLayouts.Allocate(new PipelineLayoutInfo(descriptor, layouts)));
            _backend.CreatePipelineLayout(handle, descriptor);
            return handle;
        }
    }

    /// <summary>Creates a bind group: the resources for every binding of a layout.</summary>
    public BindGroupHandle CreateBindGroup(BindGroupDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        lock (_gate)
        {
            BindGroupLayoutDescriptor? layout;
            if (_validate)
            {
                if (!ValidateBindGroup(descriptor, out layout))
                {
                    return default;
                }
            }
            else
            {
                BindGroupLayouts.Find(descriptor.Layout.Value, out layout);
            }

            var handle = new BindGroupHandle(BindGroups.Allocate(new BindGroupInfo(descriptor, layout ?? new BindGroupLayoutDescriptor([]))));
            _backend.CreateBindGroup(handle, descriptor);
            return handle;
        }
    }

    /// <summary>
    /// Creates a render pipeline. It returns at once; the pipeline may not be ready yet (ADR 0008), and drawing with a pending pipeline is a named
    /// validation error.
    /// </summary>
    public RenderPipelineHandle CreateRenderPipeline(RenderPipelineDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        lock (_gate)
        {
            PipelineLayoutInfo? layout;
            if (_validate)
            {
                if (!ValidateRenderPipeline(descriptor, out layout))
                {
                    return default;
                }
            }
            else
            {
                PipelineLayouts.Find(descriptor.Layout.Value, out layout);
            }

            var handle = new RenderPipelineHandle(RenderPipelines.Allocate(new RenderPipelineInfo(descriptor, layout ?? new PipelineLayoutInfo(new PipelineLayoutDescriptor([]), []))));
            _backend.CreateRenderPipeline(handle, descriptor);
            return handle;
        }
    }

    /// <summary>
    /// Whether the render pipeline can be used yet. Vulkan and Direct3D 12 make a pipeline before <see cref="CreateRenderPipeline"/> returns; a browser makes it asynchronously, and a pass that draws with a pipeline
    /// that is not ready is refused (<c>PipelineNotReady</c>). A Renderer that must not lose a step to that asks first. A handle that is not a live pipeline is not ready.
    /// </summary>
    public bool IsPipelineReady(RenderPipelineHandle handle)
    {
        lock (_gate)
        {
            return RenderPipelines.Find(handle.Value, out _) == HandleState.Live && _backend.IsPipelineReady(handle);
        }
    }

    /// <summary>Whether the compute pipeline can be used yet; see <see cref="IsPipelineReady(RenderPipelineHandle)"/>.</summary>
    public bool IsPipelineReady(ComputePipelineHandle handle)
    {
        lock (_gate)
        {
            return ComputePipelines.Find(handle.Value, out _) == HandleState.Live && _backend.IsPipelineReady(handle);
        }
    }

    /// <summary>Creates a compute pipeline. It returns at once; see <see cref="CreateRenderPipeline"/>.</summary>
    public ComputePipelineHandle CreateComputePipeline(ComputePipelineDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        lock (_gate)
        {
            PipelineLayoutInfo? layout;
            if (_validate)
            {
                if (!ValidateComputePipeline(descriptor, out layout))
                {
                    return default;
                }
            }
            else
            {
                PipelineLayouts.Find(descriptor.Layout.Value, out layout);
            }

            var handle = new ComputePipelineHandle(ComputePipelines.Allocate(new ComputePipelineInfo(descriptor, layout ?? new PipelineLayoutInfo(new PipelineLayoutDescriptor([]), []))));
            _backend.CreateComputePipeline(handle, descriptor);
            return handle;
        }
    }

    /// <summary>Destroys a buffer. It becomes unusable for new work at once; real destruction waits until no in-flight Frame can use it.</summary>
    public void Destroy(BufferHandle handle) => DestroyHandle(Buffers, handle.Value);

    /// <summary>Destroys a texture. See <see cref="Destroy(BufferHandle)"/>.</summary>
    public void Destroy(TextureHandle handle) => DestroyHandle(Textures, handle.Value);

    /// <summary>Destroys a sampler. See <see cref="Destroy(BufferHandle)"/>.</summary>
    public void Destroy(SamplerHandle handle) => DestroyHandle(Samplers, handle.Value);

    /// <summary>Destroys a shader module. See <see cref="Destroy(BufferHandle)"/>.</summary>
    public void Destroy(ShaderModuleHandle handle) => DestroyHandle(ShaderModules, handle.Value);

    /// <summary>Destroys a bind group layout. See <see cref="Destroy(BufferHandle)"/>.</summary>
    public void Destroy(BindGroupLayoutHandle handle) => DestroyHandle(BindGroupLayouts, handle.Value);

    /// <summary>Destroys a pipeline layout. See <see cref="Destroy(BufferHandle)"/>.</summary>
    public void Destroy(PipelineLayoutHandle handle) => DestroyHandle(PipelineLayouts, handle.Value);

    /// <summary>Destroys a bind group. See <see cref="Destroy(BufferHandle)"/>.</summary>
    public void Destroy(BindGroupHandle handle) => DestroyHandle(BindGroups, handle.Value);

    /// <summary>Destroys a render pipeline. See <see cref="Destroy(BufferHandle)"/>.</summary>
    public void Destroy(RenderPipelineHandle handle) => DestroyHandle(RenderPipelines, handle.Value);

    /// <summary>Destroys a compute pipeline. See <see cref="Destroy(BufferHandle)"/>.</summary>
    public void Destroy(ComputePipelineHandle handle) => DestroyHandle(ComputePipelines, handle.Value);

    /// <summary>Creates a single-use Command Encoder.</summary>
    public CommandEncoder CreateCommandEncoder(string? label = null)
    {
        lock (_gate)
        {
            return new CommandEncoder(this, _backend.CreateEncoder(label), label);
        }
    }

    /// <summary>
    /// Ends the current Frame: the Backend closes everything queued and submitted in it, the Frame number advances, and destroyed
    /// resources whose frames-in-flight window has passed are really destroyed.
    /// </summary>
    public void EndFrame()
    {
        lock (_gate)
        {
            _backend.EndFrame(FrameIndex);
            if (!_backbuffer.IsNull)
            {
                // The backbuffer lives for the one Frame it was acquired in; its real destruction is deferred like any texture's.
                DestroyHandle(Textures, _backbuffer.Value);
                _backbuffer = default;
            }

            FrameIndex++;
            RetireDestroyed();
        }
    }

    private void RetireDestroyed()
    {
        for (var i = 0; i < _destroyed.Count;)
        {
            var (table, value, frame) = _destroyed[i];
            if (FrameIndex >= frame + (ulong)FramesInFlight && _backend.CompletedFrameCount > frame)
            {
                table.Retire(value);
                _destroyed.RemoveAt(i);
            }
            else
            {
                i++;
            }
        }
    }

    /// <summary>Returns and clears the diagnostics the validation layer has reported since the last call.</summary>
    public IReadOnlyList<ValidationDiagnostic> TakeDiagnostics()
    {
        lock (_gate)
        {
            var taken = _diagnostics.ToArray();
            _diagnostics.Clear();
            return taken;
        }
    }

    internal void Report(ValidationError error, string message)
    {
        var diagnostic = new ValidationDiagnostic(error, message);
        lock (_gate)
        {
            _diagnostics.Add(diagnostic);
        }

        _sink?.Invoke(diagnostic);
    }

    /// <summary>
    /// Looks a handle up for new work, reporting a null, stale or destroyed handle by name. <paramref name="role"/> says what the handle was
    /// for, such as <c>the pipeline</c>, so the message points at the misuse.
    /// </summary>
    internal bool Resolve<T>(ResourceTable<T> table, ulong value, string role, out T info)
        where T : class
    {
        HandleState state;
        T? found;
        lock (_gate)
        {
            state = table.Find(value, out found);
        }

        switch (state)
        {
            case HandleState.Live:
                info = found!;
                return true;
            case HandleState.Null:
                Report(ValidationError.NullHandle, $"{role}: the {table.Kind} handle is the null handle (default).");
                break;
            case HandleState.Destroyed:
                Report(ValidationError.UseAfterDestroy, $"{role}: the {table.Kind} {GpuHandle.Format(string.Empty, value)} was destroyed; destroyed resources may not be used by new work.");
                break;
            default:
                Report(ValidationError.StaleHandle, $"{role}: the {table.Kind} {GpuHandle.Format(string.Empty, value)} no longer exists (its slot was released or reused).");
                break;
        }

        info = null!;
        return false;
    }

    private void DestroyHandle<T>(ResourceTable<T> table, ulong value)
        where T : class
    {
        lock (_gate)
        {
            switch (table.Find(value, out _))
            {
                case HandleState.Live:
                    table.MarkDestroyed(value);
                    _destroyed.Add((table, value, FrameIndex));
                    break;
                case HandleState.Destroyed:
                    if (_validate)
                    {
                        Report(ValidationError.DoubleDestroy, $"destroy: the {table.Kind} {GpuHandle.Format(string.Empty, value)} was already destroyed.");
                    }

                    break;
                case HandleState.Null:
                    if (_validate)
                    {
                        Report(ValidationError.NullHandle, $"destroy: the {table.Kind} handle is the null handle (default).");
                    }

                    break;
                default:
                    if (_validate)
                    {
                        Report(ValidationError.StaleHandle, $"destroy: the {table.Kind} {GpuHandle.Format(string.Empty, value)} no longer exists.");
                    }

                    break;
            }
        }
    }
}
