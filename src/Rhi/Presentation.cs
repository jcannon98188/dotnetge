using System;

namespace DotNetGE.Rhi;

/// <summary>The window system a <see cref="NativeWindow"/> belongs to.</summary>
[UnstableApi]
public enum NativeWindowKind
{
    /// <summary>No window.</summary>
    None = 0,

    /// <summary>A Win32 window: <see cref="NativeWindow.Display"/> is the <c>HINSTANCE</c> and <see cref="NativeWindow.Window"/> the <c>HWND</c>.</summary>
    Win32 = 1,

    /// <summary>An X11 window: <see cref="NativeWindow.Display"/> is the <c>Display*</c> and <see cref="NativeWindow.Window"/> the <c>Window</c> id.</summary>
    Xlib = 2,

    /// <summary>A Wayland surface: <see cref="NativeWindow.Display"/> is the <c>wl_display*</c> and <see cref="NativeWindow.Window"/> the <c>wl_surface*</c>.</summary>
    Wayland = 3,

    /// <summary>A browser canvas (ADR 0021): the Platform Layer's page half owns it and the executor beside the <c>GPUDevice</c> configures it, so <see cref="NativeWindow.Display"/> and <see cref="NativeWindow.Window"/> carry no handle.</summary>
    Canvas = 4,
}

/// <summary>
/// The OS handles of the window the Platform Layer shows: all a Vulkan Backend needs to make a presentable surface (ADR 0008). The Platform Layer owns the
/// window; this is only a borrowed description of it, valid until the layer reports a new Surface generation.
/// </summary>
[UnstableApi]
public readonly record struct NativeWindow(NativeWindowKind Kind, nint Display, nint Window);

/// <summary>
/// What the Graphics Service tells the Device about the Surface (ADR 0016, ADR 0033): the window, its size in pixels and its generation. A zero size is
/// the layer reporting that the OS surface is gone (a mobile layer in the background), so nothing can be presented; a new <see cref="Generation"/> means
/// the layer made a new OS surface, so the Backend must make a new presentable surface and swapchain from <see cref="Window"/>.
/// </summary>
[UnstableApi]
public readonly record struct SurfaceTarget(NativeWindow Window, uint Width, uint Height, ulong Generation);

/// <summary>Whether the Device can present right now.</summary>
public enum SurfaceStatus
{
    /// <summary>Nothing can be presented: no Surface was configured, its size is zero, or the swapchain is gone. Frames still run; <see cref="Device.AcquireBackbuffer"/> yields the null handle.</summary>
    Unavailable = 0,

    /// <summary>A swapchain exists: <see cref="Device.AcquireBackbuffer"/> can hand out the Frame's backbuffer.</summary>
    Ready = 1,
}

/// <summary>
/// The part of the Backend SPI that presents to a window: a Backend with a swapchain implements it besides <see cref="IBackend"/>. The Device issues the
/// handle of the Frame's backbuffer, the Backend ties it to the acquired swapchain image and presents that image when the Frame ends.
/// </summary>
[UnstableApi]
public interface IPresentingBackend
{
    /// <summary>The format of the backbuffer while <see cref="ConfigureSurface"/> reported <see cref="SurfaceStatus.Ready"/>.</summary>
    TextureFormat SurfaceFormat { get; }

    /// <summary>
    /// Makes the Backend present to <paramref name="target"/>. Null or a zero size drops the swapchain (and the surface, so the OS can free the window's
    /// native resources) and returns <see cref="SurfaceStatus.Unavailable"/>. A target with a new generation makes a new surface and swapchain; the
    /// same generation with a new size remakes only the swapchain; the same target again does nothing. All work in flight is drained first, so a
    /// swapchain or surface is never destroyed while the GPU uses it.
    /// </summary>
    SurfaceStatus ConfigureSurface(SurfaceTarget? target);

    /// <summary>
    /// Acquires the next swapchain image for this Frame and reports its size. Returns false when no image can be had right now (the swapchain is gone
    /// or out of date); the Frame then runs without presenting. On true the Device issues a handle for the image and calls <see cref="BindBackbuffer"/>.
    /// </summary>
    bool TryAcquireBackbuffer(out uint width, out uint height);

    /// <summary>Ties the acquired image to <paramref name="backbuffer"/>, so passes and readbacks that name the handle use the image; the Backend presents it when the Frame ends.</summary>
    void BindBackbuffer(TextureHandle backbuffer);
}
