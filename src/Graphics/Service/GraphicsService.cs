using System;
using System.Collections.Generic;
using DotNetGE.Hosting;
using DotNetGE.Rhi;

namespace DotNetGE.Graphics;

/// <summary>
/// The Graphics Service (ADR 0008, ADR 0010, ADR 0033): it owns the one <see cref="Rhi.Device"/> and the presentation target of the Surface the Platform Layer describes. Each Frame it
/// hands out the backbuffer and the Command Encoders the Render Systems record into, submits the encoders in the order they were handed out (the serial System order) when the Render
/// Phase ends, ends the Device's Frame, which paces the CPU against the GPU and presents, and keeps the pool of transient textures the Renderers share. It recreates its swapchain
/// by itself when the Surface changes, and drains every in-flight Frame in the final <see cref="LifecycleState.Suspending"/> Frame.
/// </summary>
/// <remarks>
/// A Game registers it as a Service (<c>game.Services.Add(graphics)</c>), and the Game then calls <see cref="BeginRender"/> and <see cref="EndRender"/> around the Render Phase.
/// Offline code (a Case, a tool) calls them itself, with a Frame Request that describes the size it wants; on a Device that cannot present the backbuffer is then an offscreen texture.
/// </remarks>
[UnstableApi]
[Service]
public sealed class GraphicsService : IRenderBoundary, IDisposable
{
    private readonly GraphicsOptions _options;
    private readonly List<CommandEncoder> _encoders = [];
    private readonly object _gate = new();
    private TextureHandle _offscreen;
    private uint _offscreenWidth;
    private uint _offscreenHeight;
    private (uint Generation, uint Width, uint Height, NativeWindow Window) _configuredFor;
    private bool _configured;
    private SurfaceStatus _status;
    private LifecycleState _lifecycle;
    private bool _disposed;

    /// <summary>Creates the Service over <paramref name="device"/>. The Service uses the Device from then on; whoever made the Backend disposes it after the Service.</summary>
    public GraphicsService(Device device, GraphicsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        Device = device;
        _options = options ?? new GraphicsOptions();
        TransientTextures = new TransientTexturePool(device, _options.TransientFramesBeforeEviction);
    }

    /// <summary>The one Device. Renderers are made on it.</summary>
    public Device Device { get; }

    /// <summary>The pool of render targets that live for part of a Frame, shared by every Renderer (ADR 0010).</summary>
    public TransientTexturePool TransientTextures { get; }

    /// <summary>The Frame Request of the Frame being rendered, as <see cref="BeginRender"/> was given it.</summary>
    public FrameRequest Request { get; private set; }

    /// <summary>The texture to draw this Frame's picture into, or the null handle when there is none (see <see cref="HasBackbuffer"/>).</summary>
    public TextureHandle Backbuffer { get; private set; }

    /// <summary>True when this Frame has a backbuffer. It has none while the Surface has no area (a minimised window, a mobile layer in the background) or the swapchain is gone; the Renderers then draw nothing.</summary>
    public bool HasBackbuffer => !Backbuffer.IsNull;

    /// <summary>The width in pixels of <see cref="Backbuffer"/>; zero when there is none.</summary>
    public uint BackbufferWidth { get; private set; }

    /// <summary>The height in pixels of <see cref="Backbuffer"/>; zero when there is none.</summary>
    public uint BackbufferHeight { get; private set; }

    /// <summary>The format <see cref="Backbuffer"/> has, which a Renderer's pipelines are made for: the Backend's surface format when it presents, <see cref="GraphicsOptions.OffscreenFormat"/> when it does not.</summary>
    public TextureFormat BackbufferFormat => Presents ? Device.SurfaceFormat : _options.OffscreenFormat;

    /// <summary>
    /// Makes a Command Encoder for a Render System to record into. Encoders are submitted in the order they are handed out, which is the System order, whichever finishes recording
    /// first. Safe to call from several threads, though the order then follows the calls. A System finishes its encoder and does not submit it: the Service does, once.
    /// </summary>
    public CommandEncoder CreateCommandEncoder(string? label = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            var encoder = Device.CreateCommandEncoder(label);
            _encoders.Add(encoder);
            return encoder;
        }
    }

    /// <summary>
    /// Starts a Frame: tells the Device about a changed Surface (a new swapchain for a new generation or size), acquires the backbuffer, and records the pass that clears it.
    /// A Frame that was begun and never ended (a System threw) is abandoned: its encoders are dropped.
    /// </summary>
    public void BeginRender(in FrameRequest request)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            _encoders.Clear();
        }

        Request = request;
        _lifecycle = request.Lifecycle;
        Backbuffer = default;
        BackbufferWidth = 0;
        BackbufferHeight = 0;
        if (Presents)
        {
            AcquireFromSwapchain(request.Surface);
        }
        else if (_options.OffscreenBackbuffer)
        {
            AcquireOffscreen(request.Surface);
        }

        if (HasBackbuffer && _options.ClearColor is { } clear)
        {
            var encoder = CreateCommandEncoder("graphics clear");
            encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(Backbuffer, LoadOp.Clear, StoreOp.Store, clear)])).End();
            encoder.Finish();
        }
    }

    /// <summary>
    /// Ends the Frame: submits the Command Encoders in order (an unfinished one is reported by the Device and skipped), advances the transient pool and ends the Device's Frame, which
    /// presents the backbuffer and waits for the GPU if too many Frames are in flight. In the final <see cref="LifecycleState.Suspending"/> Frame it then drains every in-flight Frame, so
    /// no GPU work is left when the platform takes the GPU away (ADR 0033).
    /// </summary>
    public void EndRender()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SubmitFinished();
        TransientTextures.EndFrame();
        Device.EndFrame();
        Backbuffer = default;
        if (_lifecycle == LifecycleState.Suspending)
        {
            Device.WaitIdle();
        }
    }

    /// <summary>
    /// Submits the Command Encoders handed out so far in the order they were handed out, without ending the Frame. Offline code uses it to have a Queue read-back include them
    /// (<see cref="Queue.ReadTexture"/> answers with everything submitted by then); <see cref="EndRender"/> does it too.
    /// </summary>
    public void SubmitFinished()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        CommandEncoder[] pending;
        lock (_gate)
        {
            pending = _encoders.ToArray();
            _encoders.Clear();
        }

        Device.Queue.Submit(pending);
    }

    /// <summary>Drains the GPU, then releases the transient textures and the offscreen backbuffer. It does not dispose the Backend, which whoever made it does.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Device.WaitIdle();
        TransientTextures.Dispose();
        if (!_offscreen.IsNull)
        {
            Device.Destroy(_offscreen);
            _offscreen = default;
        }
    }

    private bool Presents => Device.CanPresent && _options.PresentToSurface;

    private void AcquireFromSwapchain(in SurfaceDescription surface)
    {
        var window = ToNative(surface.Window);
        var width = (uint)Math.Max(0, surface.Width);
        var height = (uint)Math.Max(0, surface.Height);
        var key = (surface.Generation, width, height, window);
        var presentable = window.Kind != NativeWindowKind.None && width > 0 && height > 0;

        // A changed Surface is told to the Device once; a Surface that could not be presented to is asked again each Frame, so a window the OS lost and gave back is picked up without a new generation.
        if (!_configured || key != _configuredFor || (_status == SurfaceStatus.Unavailable && presentable))
        {
            _configured = true;
            _configuredFor = key;
            _status = Device.ConfigureSurface(window.Kind == NativeWindowKind.None ? null : new SurfaceTarget(window, width, height, surface.Generation));
        }

        if (_status != SurfaceStatus.Ready)
        {
            return;
        }

        var backbuffer = Device.AcquireBackbuffer();
        if (!backbuffer.IsNull)
        {
            Backbuffer = backbuffer;
            BackbufferWidth = Device.BackbufferWidth;
            BackbufferHeight = Device.BackbufferHeight;
        }
    }

    private void AcquireOffscreen(in SurfaceDescription surface)
    {
        var width = (uint)Math.Max(0, surface.Width);
        var height = (uint)Math.Max(0, surface.Height);
        if (width == 0 || height == 0)
        {
            return;
        }

        if (_offscreen.IsNull || _offscreenWidth != width || _offscreenHeight != height)
        {
            if (!_offscreen.IsNull)
            {
                Device.Destroy(_offscreen);
            }

            _offscreen = Device.CreateTexture(new TextureDescriptor(width, height, _options.OffscreenFormat, TextureUsage.RenderAttachment | TextureUsage.CopySrc | TextureUsage.TextureBinding, Label: "backbuffer"));
            _offscreenWidth = width;
            _offscreenHeight = height;
        }

        Backbuffer = _offscreen;
        BackbufferWidth = width;
        BackbufferHeight = height;
    }

    private static NativeWindow ToNative(SurfaceWindow window)
    {
        if (window.IsNone)
        {
            return default;
        }

        var kind = window.Kind switch
        {
            SurfaceWindowKind.Win32 => NativeWindowKind.Win32,
            SurfaceWindowKind.Xlib => NativeWindowKind.Xlib,
            SurfaceWindowKind.Wayland => NativeWindowKind.Wayland,
            SurfaceWindowKind.Canvas => NativeWindowKind.Canvas,
            _ => NativeWindowKind.None,
        };
        return kind == NativeWindowKind.None ? default : new NativeWindow(kind, window.Display, window.Handle);
    }
}
