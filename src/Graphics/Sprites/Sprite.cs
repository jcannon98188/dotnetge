using System;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Graphics;

/// <summary>Switches on a <see cref="Sprite"/>.</summary>
[Flags]
[UnstableApi]
public enum SpriteFlags : byte
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>The sprite is mirrored left to right, about its pivot.</summary>
    FlipX = 1,

    /// <summary>The sprite is mirrored top to bottom, about its pivot.</summary>
    FlipY = 2,
}

/// <summary>
/// A Sprite is a Component on an Entity that also has a <see cref="DotNetGE.Transforms.WorldTransform"/>: it draws one image of a sprite atlas at the Entity's position, rotation and
/// scale (ADR 0010, ADR 0028; the foundation owns it so 2D, UI and particle code share one definition). The image is drawn upright in the Entity's XY plane, facing +Z, so a default
/// orthographic camera sees it as it was authored. A Sprite whose image has not finished loading is not drawn. A default value draws nothing visible (its tint is transparent): make one
/// with <see cref="Create"/>.
/// </summary>
[Component]
[UnstableApi]
public partial struct Sprite
{
    /// <summary>The default for <see cref="PixelsPerUnit"/>: a hundred image pixels to a world unit.</summary>
    public const float DefaultPixelsPerUnit = 100f;

    /// <summary>The sprite to draw: a Sub-asset of an atlas, such as <c>AssetId.FromPath("sprites/hero.atlas", "sprites/idle")</c>.</summary>
    public AssetRef<SpriteAsset> Image;

    /// <summary>A colour multiplied into every texel, as linear red, green, blue and alpha. White (1, 1, 1, 1) draws the image as it is; the alpha fades it.</summary>
    public Vector4 Tint;

    /// <summary>The sprites draw in increasing sort layer, so a sprite with a higher one draws over a lower one whatever its depth. Within a layer, sprites farther from the camera draw first.</summary>
    public int SortLayer;

    /// <summary>The render layer, 0 to 31, that a <see cref="Camera"/>'s <see cref="Camera.LayerMask"/> selects on.</summary>
    public byte RenderLayer;

    /// <summary>Mirroring.</summary>
    public SpriteFlags Flags;

    /// <summary>How many image pixels make up one world unit; at 0 or less the sprite uses <see cref="DefaultPixelsPerUnit"/>.</summary>
    public float PixelsPerUnit;

    /// <summary>An opaque, unmirrored sprite on layer 0 that shows <paramref name="image"/> at <see cref="DefaultPixelsPerUnit"/>.</summary>
    public static Sprite Create(AssetRef<SpriteAsset> image) => new()
    {
        Image = image,
        Tint = Vector4.One,
        PixelsPerUnit = DefaultPixelsPerUnit,
    };
}
