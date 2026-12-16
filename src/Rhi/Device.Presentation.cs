using System;

namespace DotNetGE.Rhi;

public sealed partial class Device
{
    private TextureHandle _backbuffer;

    /// <summary>The one shader format the Backend consumes (see <see cref="BackendCapabilities.ShaderFormat"/>).</summary>
    public ShaderFormat ShaderFormat => _backend.Capabilities.ShaderFormat;

    /// <summary>Whether the Backend can present to a window at all: a swapchain Backend such as Vulkan can, the null Backend cannot.</summary>
    public bool CanPresent => _backend is IPresentingBackend;

    /// <summary>
    /// The format of the backbuffer a presenting Backend hands out, which a Renderer's pipelines must target: the Backend's preferred format until a swapchain exists, the format
    /// of the swapchain after, and <see cref="TextureFormat.Undefined"/> when the Backend cannot present.
    /// </summary>
    [UnstableApi]
    public TextureFormat SurfaceFormat => _backend is IPresentingBackend presenting ? presenting.SurfaceFormat : TextureFormat.Undefined;

    /// <summary>The width in pixels of the backbuffer <see cref="AcquireBackbuffer"/> last handed out, which can differ from the Surface's while a resize is being absorbed; zero before any.</summary>
    [UnstableApi]
    public uint BackbufferWidth { get; private set; }

    /// <summary>The height in pixels of the backbuffer <see cref="AcquireBackbuffer"/> last handed out; zero before any.</summary>
    [UnstableApi]
    public uint BackbufferHeight { get; private set; }

    /// <summary>
    /// Waits until every Frame ended so far has finished on the GPU and every <see cref="Readback"/> they asked for has been answered. The Graphics Service
    /// calls it in the final <c>Suspending</c> Frame, so the platform's ban on GPU work after backgrounding holds (ADR 0033), before it changes the Surface, and at
    /// shutdown. Destroyed resources whose frames-in-flight window has passed are really destroyed.
    /// </summary>
    public void WaitIdle()
    {
        lock (_gate)
        {
            _backend.WaitIdle();
            RetireDestroyed();
        }
    }

    /// <summary>
    /// Tells the Device about the Surface the Platform Layer shows (ADR 0033): its window, size and generation. Call it on a Surface change, never per Frame.
    /// A zero size means the OS surface is gone and nothing can be presented; a new generation recreates the platform surface and the swapchain. The Device
    /// first drains in-flight Frames, so nothing the GPU still uses is destroyed. Surface loss is recoverable and never fatal.
    /// </summary>
    /// <returns>Whether a backbuffer can now be acquired.</returns>
    /// <exception cref="InvalidOperationException">The Backend cannot present (see <see cref="CanPresent"/>).</exception>
    [UnstableApi]
    public SurfaceStatus ConfigureSurface(SurfaceTarget? target)
    {
        var presenting = RequirePresenting();
        lock (_gate)
        {
            _backbuffer = default;
            return presenting.ConfigureSurface(target);
        }
    }

    /// <summary>
    /// The texture to render this Frame's image into, to be presented when the Frame ends: a render attachment that also has <see cref="TextureUsage.CopySrc"/>,
    /// in the Backend's surface format. A Frame has at most one; asking again returns the same handle. Yields the null handle when nothing can be presented
    /// (see <see cref="SurfaceStatus.Unavailable"/>), and the Frame then skips its presentation work.
    /// </summary>
    public TextureHandle AcquireBackbuffer()
    {
        var presenting = RequirePresenting();
        lock (_gate)
        {
            if (!_backbuffer.IsNull)
            {
                return _backbuffer;
            }

            if (!presenting.TryAcquireBackbuffer(out var width, out var height))
            {
                return default;
            }

            BackbufferWidth = width;
            BackbufferHeight = height;

            var handle = new TextureHandle(Textures.Allocate(new TextureDescriptor(width, height, presenting.SurfaceFormat, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: "backbuffer")));
            presenting.BindBackbuffer(handle);
            _backbuffer = handle;
            return handle;
        }
    }

    private IPresentingBackend RequirePresenting() =>
        _backend as IPresentingBackend ?? throw new InvalidOperationException($"The {_backend.Name} Backend has no swapchain: it cannot present to a window.");
}
