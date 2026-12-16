using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Graphics;
using DotNetGE.Transforms;

namespace DotNetGE.Renderer2D;

/// <summary>
/// One sprite as the batcher sees it: the world matrix to draw it at (already blended between Fixed Updates for an Interpolated Entity), the loaded sprite and the Sprite Component's
/// settings. The Render System makes one per Entity that has a <see cref="Sprite"/> whose image is loaded.
/// </summary>
/// <param name="Entity">The Entity's value, the last thing sprites at the same layer and depth are ordered by.</param>
/// <param name="World">Where, how turned and how large the sprite is drawn.</param>
/// <param name="Asset">The loaded sprite.</param>
/// <param name="Tint">The colour multiplied into the image, linear red, green, blue and alpha.</param>
/// <param name="SortLayer">The sort layer.</param>
/// <param name="RenderLayer">The render layer, 0 to 31.</param>
/// <param name="Flags">The mirroring.</param>
/// <param name="PixelsPerUnit">Image pixels to a world unit; 0 or less means <see cref="Sprite.DefaultPixelsPerUnit"/>.</param>
[UnstableApi]
public readonly record struct SpriteCandidate(ulong Entity, Matrix4x4 World, SpriteAsset Asset, Vector4 Tint, int SortLayer, byte RenderLayer, SpriteFlags Flags, float PixelsPerUnit);

/// <summary>
/// What the GPU reads for one sprite, 112 bytes: the model matrix, the quad's corners in the sprite's own space (left, bottom, right, top, in world units, Y up), the texture rectangle
/// (left, top, right, bottom, with V growing downward like the page's rows) and the tint. The vertex shader makes the six vertices of the quad from them; there is no vertex buffer.
/// </summary>
[UnstableApi]
[StructLayout(LayoutKind.Sequential)]
public struct SpriteInstance
{
    /// <summary>The size in bytes, which the shader's structure and the buffer's stride agree on.</summary>
    public const int Size = 112;

    /// <summary>The sprite's world matrix, in <see cref="Matrix4x4"/>'s row-vector layout.</summary>
    public Matrix4x4 Model;

    /// <summary>Left, bottom, right and top of the quad in the sprite's own space.</summary>
    public Vector4 Rect;

    /// <summary>Left U, top V, right U and bottom V of the texels the quad shows.</summary>
    public Vector4 Uv;

    /// <summary>The tint.</summary>
    public Vector4 Tint;
}

/// <summary>A run of sprites drawn together: consecutive in drawing order and sampling the same atlas page, so one bind of the page and one draw call covers them.</summary>
/// <param name="Atlas">The atlas whose page the sprites sample.</param>
/// <param name="Page">The page of the atlas.</param>
/// <param name="FirstInstance">The index of the first sprite of the run in the batcher's instances.</param>
/// <param name="InstanceCount">How many sprites are in the run.</param>
[UnstableApi]
public readonly record struct SpriteBatch(SpriteAtlas Atlas, int Page, int FirstInstance, int InstanceCount);

/// <summary>What the batcher needs to know about a camera: its view matrix (for depth), its view-projection matrix (for culling) and the render layers it shows.</summary>
/// <param name="View">The view matrix.</param>
/// <param name="ViewProjection">The matrix from world to clip space.</param>
/// <param name="LayerMask">Bit n set shows render layer n.</param>
[UnstableApi]
public readonly record struct SpriteCameraView(Matrix4x4 View, Matrix4x4 ViewProjection, uint LayerMask)
{
    /// <summary>The view of <paramref name="camera"/> at <paramref name="world"/> drawing into a target of the given size, with the camera's own viewport mapped into clip space.</summary>
    public static SpriteCameraView Create(in Camera camera, in WorldTransform world, uint targetWidth, uint targetHeight) =>
        new(CameraMath.View(world), SpriteBatcher.ClipMatrix(camera, world, targetWidth, targetHeight), camera.LayerMask);
}

/// <summary>
/// The pure half of the 2D Renderer: from the sprites in a World and one camera it decides which are drawn, in what order, and as how many batches, and writes what the GPU reads for each.
/// Sprites on a render layer the camera does not show, sprites whose quad is wholly outside the camera's view and sprites with no alpha are left out. The rest draw in increasing sort
/// layer; within one layer the sprite farther along the camera's view direction draws first; sprites level with each other draw in Entity order. Consecutive sprites that sample the same
/// atlas page share a batch. The result depends only on the input, so a Case holds it by value.
/// </summary>
[UnstableApi]
public sealed class SpriteBatcher
{
    private SpriteInstance[] _instances = new SpriteInstance[64];
    private Item[] _items = new Item[64];
    private SpriteCandidate[] _kept = new SpriteCandidate[64];
    private readonly List<SpriteBatch> _batches = [];
    private int _count;

    /// <summary>The sprites of the last <see cref="Build"/> in drawing order.</summary>
    public ReadOnlySpan<SpriteInstance> Instances => _instances.AsSpan(0, _count);

    /// <summary>The batches of the last <see cref="Build"/>, in drawing order; each indexes <see cref="Instances"/>.</summary>
    public IReadOnlyList<SpriteBatch> Batches => _batches;

    /// <summary>
    /// The matrix from world to clip space for <paramref name="camera"/>: its view and projection followed by the map that squeezes clip space into the camera's viewport of the target, so
    /// a camera that covers part of the target draws there and the fragment stage cuts off what overflows.
    /// </summary>
    public static Matrix4x4 ClipMatrix(in Camera camera, in WorldTransform world, uint targetWidth, uint targetHeight)
    {
        var viewProjection = CameraMath.ViewProjection(camera, world, targetWidth, targetHeight);
        var scaleX = camera.ViewportWidth;
        var scaleY = camera.ViewportHeight;
        var shiftX = (2 * camera.ViewportX) + camera.ViewportWidth - 1;
        var shiftY = 1 - (2 * camera.ViewportY) - camera.ViewportHeight;
        var remap = new Matrix4x4(
            scaleX, 0, 0, 0,
            0, scaleY, 0, 0,
            0, 0, 1, 0,
            shiftX, shiftY, 0, 1);
        return viewProjection * remap;
    }

    /// <summary>The quad of a sprite in its own space: left, bottom, right and top in world units, after the trim, the pivot, the scale of the image and the mirroring.</summary>
    public static Vector4 QuadRect(in SpriteFrame frame, float pixelsPerUnit, SpriteFlags flags)
    {
        var perUnit = pixelsPerUnit > 0 ? pixelsPerUnit : Sprite.DefaultPixelsPerUnit;
        var pivotX = frame.PivotX * frame.OriginalWidth;
        var pivotY = frame.PivotY * frame.OriginalHeight;
        var left = (frame.TrimX - pivotX) / perUnit;
        var right = (frame.TrimX + frame.Width - pivotX) / perUnit;
        var top = (frame.OriginalHeight - frame.TrimY - pivotY) / perUnit;
        var bottom = (frame.OriginalHeight - frame.TrimY - frame.Height - pivotY) / perUnit;
        if ((flags & SpriteFlags.FlipX) != 0)
        {
            (left, right) = (-right, -left);
        }

        if ((flags & SpriteFlags.FlipY) != 0)
        {
            (bottom, top) = (-top, -bottom);
        }

        return new Vector4(left, bottom, right, top);
    }

    /// <summary>The texture rectangle of a sprite: left U, top V, right U and bottom V, with the columns or rows swapped for a mirrored sprite.</summary>
    public static Vector4 QuadUv(in SpriteFrame frame, SpriteFlags flags)
    {
        var (u0, u1) = (flags & SpriteFlags.FlipX) != 0 ? (frame.U1, frame.U0) : (frame.U0, frame.U1);
        var (v0, v1) = (flags & SpriteFlags.FlipY) != 0 ? (frame.V1, frame.V0) : (frame.V0, frame.V1);
        return new Vector4(u0, v0, u1, v1);
    }

    /// <summary>Works out what <paramref name="camera"/> draws of <paramref name="sprites"/>; returns how many sprites that is.</summary>
    public int Build(in SpriteCameraView camera, ReadOnlySpan<SpriteCandidate> sprites)
    {
        _batches.Clear();
        _count = 0;
        EnsureCapacity(sprites.Length);

        var kept = 0;
        foreach (var sprite in sprites)
        {
            if (sprite.Asset is null || sprite.Tint.W <= 0f || (uint)sprite.RenderLayer >= 32 || ((camera.LayerMask >> sprite.RenderLayer) & 1) == 0)
            {
                continue;
            }

            var rect = QuadRect(sprite.Asset.Frame, sprite.PixelsPerUnit, sprite.Flags);
            var toClip = sprite.World * camera.ViewProjection;
            if (IsOutside(rect, toClip))
            {
                continue;
            }

            var viewZ = Vector4.Transform(new Vector4(sprite.World.Translation, 1), camera.View).Z;
            _items[kept] = new Item(sprite.SortLayer, -viewZ, sprite.Entity, kept);
            _kept[kept] = sprite;
            kept++;
        }

        Array.Sort(_items, 0, kept, ItemComparer.Instance);

        for (var i = 0; i < kept; i++)
        {
            var sprite = _kept[_items[i].Source];
            var frame = sprite.Asset.Frame;
            _instances[i] = new SpriteInstance
            {
                Model = sprite.World,
                Rect = QuadRect(frame, sprite.PixelsPerUnit, sprite.Flags),
                Uv = QuadUv(frame, sprite.Flags),
                Tint = sprite.Tint,
            };

            var last = _batches.Count - 1;
            if (last >= 0 && ReferenceEquals(_batches[last].Atlas, sprite.Asset.Atlas) && _batches[last].Page == frame.Page)
            {
                _batches[last] = _batches[last] with { InstanceCount = _batches[last].InstanceCount + 1 };
            }
            else
            {
                _batches.Add(new SpriteBatch(sprite.Asset.Atlas, frame.Page, i, 1));
            }
        }

        _count = kept;
        Array.Clear(_kept, 0, kept);
        return kept;
    }

    private static bool IsOutside(in Vector4 rect, in Matrix4x4 toClip)
    {
        // The four corners go to clip space; the sprite is culled when all of them are beyond the same plane of the view volume (x or y outside -w..w, depth outside 0..w).
        var outsideAll = 0b111111;
        for (var corner = 0; corner < 4; corner++)
        {
            var x = (corner & 1) == 0 ? rect.X : rect.Z;
            var y = (corner & 2) == 0 ? rect.Y : rect.W;
            var clip = Vector4.Transform(new Vector4(x, y, 0, 1), toClip);
            var code = 0;
            if (clip.X < -clip.W)
            {
                code |= 1;
            }

            if (clip.X > clip.W)
            {
                code |= 2;
            }

            if (clip.Y < -clip.W)
            {
                code |= 4;
            }

            if (clip.Y > clip.W)
            {
                code |= 8;
            }

            if (clip.Z < 0)
            {
                code |= 16;
            }

            if (clip.Z > clip.W)
            {
                code |= 32;
            }

            outsideAll &= code;
        }

        return outsideAll != 0;
    }

    private void EnsureCapacity(int count)
    {
        if (_instances.Length >= count)
        {
            return;
        }

        var size = Math.Max(count, _instances.Length * 2);
        _instances = new SpriteInstance[size];
        _items = new Item[size];
        _kept = new SpriteCandidate[size];
    }

    private readonly record struct Item(int SortLayer, float Distance, ulong Entity, int Source);

    private sealed class ItemComparer : IComparer<Item>
    {
        public static readonly ItemComparer Instance = new();

        public int Compare(Item a, Item b)
        {
            var layer = a.SortLayer.CompareTo(b.SortLayer);
            if (layer != 0)
            {
                return layer;
            }

            // Farther first: a larger distance sorts earlier.
            var distance = b.Distance.CompareTo(a.Distance);
            if (distance != 0)
            {
                return distance;
            }

            var entity = a.Entity.CompareTo(b.Entity);
            return entity != 0 ? entity : a.Source.CompareTo(b.Source);
        }
    }
}
