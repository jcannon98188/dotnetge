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
    /// Whether a Device that cannot present (the null Backend, or a Vulkan Backend used offline) gets an offscreen backbuffer of the Surface's size, so Renderers draw the same way
    /// whether or not there is a window. Without it such a Device has no backbuffer.
    /// </summary>
    public bool OffscreenBackbuffer { get; init; } = true;

    /// <summary>The format of the offscreen backbuffer.</summary>
    public TextureFormat OffscreenFormat { get; init; } = TextureFormat.Rgba8Unorm;

    /// <summary>How many Frames a transient texture nobody rents is kept before it is destroyed.</summary>
    public int TransientFramesBeforeEviction { get; init; } = 8;
}
