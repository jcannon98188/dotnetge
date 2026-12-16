using DotNetGE.Rhi;

namespace DotNetGE.Graphics;

/// <summary>How a <see cref="GraphicsService"/> behaves. Every property has a default that suits a Game.</summary>
[UnstableApi]
public sealed class GraphicsOptions
{
    /// <summary>
    /// What the backbuffer is cleared to at the start of each Frame, before any Renderer draws, so a Frame in which no Camera clears still presents a defined picture. Null leaves the
    /// backbuffer as the Renderers find it, which a Game whose Cameras all clear can use to save the pass.
    /// </summary>
    public Color? ClearColor { get; init; } = new Color(0f, 0f, 0f, 1f);

    /// <summary>
    /// Whether the backbuffer is the swapchain of the Surface's window when the Device can present (the default, which a Game wants). False makes the Service ignore the window and the Backend's
    /// presentation: the backbuffer is an offscreen texture of <see cref="OffscreenFormat"/> and the Surface's size even on a Backend that could present, which offline code (a Case, a tool
    /// that renders a picture and reads it back) uses to draw on a hardware or software Vulkan Device without a window.
    /// </summary>
    public bool PresentToSurface { get; init; } = true;

    /// <summary>
    /// Whether a Device that does not present (the null Backend, or any Device when <see cref="PresentToSurface"/> is false) gets an offscreen backbuffer of the Surface's size, so Renderers draw
    /// the same way whether or not there is a window. Without it such a Device has no backbuffer.
    /// </summary>
    public bool OffscreenBackbuffer { get; init; } = true;

    /// <summary>The format of the offscreen backbuffer.</summary>
    public TextureFormat OffscreenFormat { get; init; } = TextureFormat.Rgba8Unorm;

    /// <summary>How many Frames a transient texture nobody rents is kept before it is destroyed.</summary>
    public int TransientFramesBeforeEviction { get; init; } = 8;
}
