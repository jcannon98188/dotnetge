using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Renderer2D.Cases;

/// <summary>The atlases and cameras the 2D Renderer Cases look at.</summary>
internal static class Fixtures
{
    /// <summary>Three opaque images on one page: a is 20 by 12, b is 9 by 17, c is 8 by 8.</summary>
    public static SpriteRig OnePage()
    {
        var files = new MemoryFiles().AddPng("sprites/a.png", 20, 12, 1).AddPng("sprites/b.png", 9, 17, 2).AddPng("sprites/c.png", 8, 8, 3);
        return SpriteRig.Load("{ \"images\": [\"sprites/\"] }", TextureCompression.None, files);
    }

    /// <summary>Three 20 by 20 images on a 32 by 32 page limit, so each is alone on a page of its own.</summary>
    public static SpriteRig ThreePages()
    {
        var files = new MemoryFiles().AddPng("pages/a.png", 20, 20, 1).AddPng("pages/b.png", 20, 20, 2).AddPng("pages/c.png", 20, 20, 3);
        return SpriteRig.Load("{ \"images\": [\"pages/\"], \"maxSize\": 32 }", TextureCompression.None, files);
    }

    /// <summary>A 10 by 8 image whose opaque part is 5 by 5 at (2, 1): two transparent columns on the left, three on the right, one row above and two below.</summary>
    public static SpriteRig Trimmed()
    {
        const int width = 10;
        const int height = 8;
        var pixels = new byte[width * height * 4];
        for (var y = 1; y < 6; y++)
        {
            for (var x = 2; x < 7; x++)
            {
                var i = ((y * width) + x) * 4;
                pixels[i] = 200;
                pixels[i + 1] = (byte)(x * 20);
                pixels[i + 2] = (byte)(y * 20);
                pixels[i + 3] = 255;
            }
        }

        var files = new MemoryFiles().AddRgba("sprites/t.png", width, height, pixels);
        return SpriteRig.Load("{ \"images\": [\"sprites/\"] }", TextureCompression.None, files);
    }

    public static WorldTransform At(float x, float y, float z) => new() { Matrix = Matrix4x4.CreateTranslation(x, y, z) };

    public static WorldTransform Identity => new() { Matrix = Matrix4x4.Identity };

    /// <summary>A candidate whose tint's red carries <paramref name="mark"/>, so a Case can tell the instances apart after the batcher has ordered them.</summary>
    public static SpriteCandidate Candidate(SpriteAsset asset, ulong entity, float x, float y, float z, float mark, int sortLayer = 0, byte renderLayer = 0, float pixelsPerUnit = 4, SpriteFlags flags = SpriteFlags.None) =>
        new(entity, Matrix4x4.CreateTranslation(x, y, z), asset, new Vector4(mark, 0, 0, 1), sortLayer, renderLayer, flags, pixelsPerUnit);

    /// <summary>An orthographic camera 5 units tall at the origin looking down -Z, over a target 200 by 100: it sees x in -10..10 and y in -5..5.</summary>
    public static SpriteCameraView View(Camera camera) => SpriteCameraView.Create(camera, Identity, 200, 100);

    public static List<float> Marks(SpriteBatcher batcher)
    {
        var marks = new List<float>();
        foreach (var instance in batcher.Instances)
        {
            marks.Add(instance.Tint.X);
        }

        return marks;
    }
}
