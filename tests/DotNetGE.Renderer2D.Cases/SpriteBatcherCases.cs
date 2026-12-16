using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Graphics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Renderer2D.Cases;

/// <summary>The batcher decides what a camera draws, in what order and as how many batches (ADR 0010); it is pure, so it is held by value.</summary>
public static class SpriteBatcherCases
{
    [Case]
    public static void Sprites_on_render_layers_the_camera_does_not_show_are_left_out()
    {
        var rig = Fixtures.OnePage();
        var a = rig.Get("sprites/a");
        var camera = Camera.Orthographic(5);
        camera.LayerMask = 1u << 2;
        var batcher = new SpriteBatcher();

        var count = batcher.Build(Fixtures.View(camera),
        [
            Fixtures.Candidate(a, 1, 0, 0, 0, 1, renderLayer: 2),
            Fixtures.Candidate(a, 2, 0, 0, 0, 2, renderLayer: 3),
            Fixtures.Candidate(a, 3, 0, 0, 0, 3, renderLayer: 2),
            Fixtures.Candidate(a, 4, 0, 0, 0, 4, renderLayer: 0),
            Fixtures.Candidate(a, 5, 0, 0, 0, 5, renderLayer: 40),
        ]);

        Assert.Equal(2, count);
        Assert.SequenceEqual(new[] { 1f, 3f }, Fixtures.Marks(batcher));
    }

    [Case]
    public static void Sprites_wholly_outside_the_view_or_without_alpha_or_without_an_image_are_left_out()
    {
        var rig = Fixtures.OnePage();
        var a = rig.Get("sprites/a");
        var batcher = new SpriteBatcher();

        // The camera sees x in -10..10, y in -5..5 and depth up to 1000 units either side; a is 5 by 3 units.
        var count = batcher.Build(Fixtures.View(Camera.Orthographic(5)),
        [
            Fixtures.Candidate(a, 1, 0, 0, 0, 1),
            Fixtures.Candidate(a, 2, 50, 0, 0, 2),
            Fixtures.Candidate(a, 3, 0, -30, 0, 3),
            Fixtures.Candidate(a, 4, 9, 0, 0, 4),
            Fixtures.Candidate(a, 5, 12.6f, 0, 0, 5),
            Fixtures.Candidate(a, 6, 0, 0, 2000, 6),
            Fixtures.Candidate(a, 7, 0, 0, 0, 7) with { Tint = new Vector4(7, 0, 0, 0) },
            default,
        ]);

        Assert.Equal(2, count);
        Assert.SequenceEqual(new[] { 1f, 4f }, Fixtures.Marks(batcher));
    }

    [Case]
    public static void Sprites_draw_by_sort_layer_then_far_to_near_then_by_entity()
    {
        var rig = Fixtures.OnePage();
        var a = rig.Get("sprites/a");
        var batcher = new SpriteBatcher();

        // Looking down -Z, a smaller z is farther. Entities 2, 5 and 7 are level in layer 0 and draw in entity order.
        batcher.Build(Fixtures.View(Camera.Orthographic(5)),
        [
            Fixtures.Candidate(a, 1, 0, 0, 0, 1, sortLayer: 1),
            Fixtures.Candidate(a, 7, 0, 0, 0, 5),
            Fixtures.Candidate(a, 4, 0, 0, 2, 4),
            Fixtures.Candidate(a, 2, 0, 0, 0, 2),
            Fixtures.Candidate(a, 5, 0, 0, 0, 6),
            Fixtures.Candidate(a, 3, 0, 0, -5, 3),
        ]);

        Assert.SequenceEqual(new[] { 3f, 2f, 6f, 5f, 4f, 1f }, Fixtures.Marks(batcher));
    }

    [Case]
    public static void Drawing_order_matches_an_independent_ordering_for_random_sprites()
    {
        var rig = Fixtures.OnePage();
        var assets = new[] { rig.Get("sprites/a"), rig.Get("sprites/b"), rig.Get("sprites/c") };
        var rng = new SeededRandom(CaseSeed.Use());
        var camera = Camera.Orthographic(5);
        camera.LayerMask = 0b11;
        var batcher = new SpriteBatcher();

        for (var trial = 0; trial < 40; trial++)
        {
            var count = 1 + rng.NextInt(40);
            var ids = Enumerable.Range(1, count).OrderBy(_ => rng.NextInt(1000)).ToArray();
            var sprites = new List<(ulong Entity, int Layer, int Z, int RenderLayer, int X)>();
            var candidates = new List<SpriteCandidate>();
            for (var i = 0; i < count; i++)
            {
                var sprite = (Entity: (ulong)ids[i], Layer: rng.NextInt(3), Z: rng.NextInt(4) - 2, RenderLayer: rng.NextInt(3), X: rng.NextInt(5) - 2);
                sprites.Add(sprite);
                candidates.Add(Fixtures.Candidate(assets[rng.NextInt(3)], sprite.Entity, sprite.X, 0, sprite.Z, ids[i], sprite.Layer, (byte)sprite.RenderLayer));
            }

            // The rule written as a query: shown layers only; by sort layer; farther (smaller z) first; then by Entity.
            var expected = sprites.Where(s => s.RenderLayer < 2).OrderBy(s => s.Layer).ThenBy(s => s.Z).ThenBy(s => s.Entity).Select(s => (float)s.Entity).ToArray();

            batcher.Build(Fixtures.View(camera), candidates.ToArray());

            Assert.SequenceEqual(expected, Fixtures.Marks(batcher), $"trial {trial} with {count} sprites");
        }
    }

    [Case]
    public static void Consecutive_sprites_on_one_atlas_page_share_a_batch()
    {
        var rig = Fixtures.ThreePages();
        var a = rig.Get("pages/a");
        var b = rig.Get("pages/b");
        var c = rig.Get("pages/c");
        Assert.True(a.Frame.Page != b.Frame.Page && b.Frame.Page != c.Frame.Page && a.Frame.Page != c.Frame.Page, "the fixture puts each image on its own page");
        var batcher = new SpriteBatcher();

        // Far to near: a, a, b, a, c.
        batcher.Build(Fixtures.View(Camera.Orthographic(5)),
        [
            Fixtures.Candidate(c, 5, 0, 0, 0, 5),
            Fixtures.Candidate(a, 1, 0, 0, -4, 1),
            Fixtures.Candidate(a, 4, 0, 0, -1, 4),
            Fixtures.Candidate(b, 3, 0, 0, -2, 3),
            Fixtures.Candidate(a, 2, 0, 0, -3, 2),
        ]);

        Assert.SequenceEqual(
            new[]
            {
                new SpriteBatch(a.Atlas, a.Frame.Page, 0, 2),
                new SpriteBatch(a.Atlas, b.Frame.Page, 2, 1),
                new SpriteBatch(a.Atlas, a.Frame.Page, 3, 1),
                new SpriteBatch(a.Atlas, c.Frame.Page, 4, 1),
            },
            batcher.Batches);
    }

    [Case]
    public static void A_second_build_replaces_the_first()
    {
        var rig = Fixtures.OnePage();
        var a = rig.Get("sprites/a");
        var batcher = new SpriteBatcher();
        batcher.Build(Fixtures.View(Camera.Orthographic(5)), [Fixtures.Candidate(a, 1, 0, 0, 0, 1), Fixtures.Candidate(a, 2, 0, 0, 0, 2)]);

        var count = batcher.Build(Fixtures.View(Camera.Orthographic(5)), []);

        Assert.Equal(0, count);
        Assert.Equal(0, batcher.Instances.Length);
        Assert.Equal(0, batcher.Batches.Count);
    }

    [Case]
    public static void The_quad_follows_the_trim_the_pivot_the_scale_and_the_mirroring()
    {
        var rig = Fixtures.Trimmed();
        var frame = rig.Get("sprites/t").Frame;

        // The image is 10 by 8 with its pivot in the middle, (5, 4) from the bottom left; the opaque 5 by 5 starts 2 columns in and 1 row down.
        Assert.SequenceEqual(new[] { 2, 1, 5, 5, 10, 8 }, new[] { frame.TrimX, frame.TrimY, frame.Width, frame.Height, frame.OriginalWidth, frame.OriginalHeight });

        Assert.Equal(new Vector4(-3, -2, 2, 3), SpriteBatcher.QuadRect(frame, 1, SpriteFlags.None));
        Assert.Equal(new Vector4(-2, -2, 3, 3), SpriteBatcher.QuadRect(frame, 1, SpriteFlags.FlipX));
        Assert.Equal(new Vector4(-3, -3, 2, 2), SpriteBatcher.QuadRect(frame, 1, SpriteFlags.FlipY));
        Assert.Equal(new Vector4(-2, -3, 3, 2), SpriteBatcher.QuadRect(frame, 1, SpriteFlags.FlipX | SpriteFlags.FlipY));
        Assert.Equal(new Vector4(-0.75f, -0.5f, 0.5f, 0.75f), SpriteBatcher.QuadRect(frame, 4, SpriteFlags.None));
        Assert.Equal(SpriteBatcher.QuadRect(frame, 100, SpriteFlags.None), SpriteBatcher.QuadRect(frame, 0, SpriteFlags.None), "no scale means a hundred pixels to a unit");
        Assert.Equal(SpriteBatcher.QuadRect(frame, 100, SpriteFlags.None), SpriteBatcher.QuadRect(frame, -3, SpriteFlags.None), "a negative scale means a hundred pixels to a unit too");

        Assert.Equal(new Vector4(frame.U0, frame.V0, frame.U1, frame.V1), SpriteBatcher.QuadUv(frame, SpriteFlags.None));
        Assert.Equal(new Vector4(frame.U1, frame.V0, frame.U0, frame.V1), SpriteBatcher.QuadUv(frame, SpriteFlags.FlipX));
        Assert.Equal(new Vector4(frame.U0, frame.V1, frame.U1, frame.V0), SpriteBatcher.QuadUv(frame, SpriteFlags.FlipY));
    }

    [Case]
    public static void The_pivot_is_the_point_of_the_image_that_sits_at_the_Entitys_position()
    {
        var files = new DotNetGE.Content.Cases.MemoryFiles().AddPng("sprites/a.png", 20, 12, 1);
        var rig = DotNetGE.Graphics.Cases.SpriteRig.Load(
            "{ \"images\": [\"sprites/\"], \"sprites\": { \"sprites/a\": { \"pivot\": [0, 1] } } }", DotNetGE.Content.Build.TextureCompression.None, files);
        var frame = rig.Get("sprites/a").Frame;

        // A 20 by 12 image at 4 pixels to a unit is 5 by 3 units; a pivot at the top left (0 from the left, 1 from the bottom) puts the top left corner at the position.
        Assert.Equal(new Vector4(0, -3, 5, 0), SpriteBatcher.QuadRect(frame, 4, SpriteFlags.None));
    }

    [Case]
    public static void An_instance_is_112_bytes_laid_out_as_the_shader_reads_it()
    {
        var instance = new SpriteInstance
        {
            Model = new Matrix4x4(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16),
            Rect = new Vector4(17, 18, 19, 20),
            Uv = new Vector4(21, 22, 23, 24),
            Tint = new Vector4(25, 26, 27, 28),
        };

        var bytes = MemoryMarshal.AsBytes(new[] { instance }.AsSpan());
        var floats = MemoryMarshal.Cast<byte, float>(bytes).ToArray();

        Assert.Equal(112, bytes.Length);
        Assert.Equal(SpriteInstance.Size, bytes.Length);
        Assert.SequenceEqual(Enumerable.Range(1, 28).Select(i => (float)i), floats);
    }

    [Case]
    public static void A_cameras_viewport_maps_clip_space_into_its_part_of_the_target()
    {
        var tolerance = Renderer2DTolerances.Get("clip-position");

        // The right half of a 200 by 100 target: a 100 by 100 viewport, so the camera sees x in -5..5.
        var right = Camera.Orthographic(5);
        right.ViewportX = 0.5f;
        right.ViewportWidth = 0.5f;
        var rightClip = SpriteBatcher.ClipMatrix(right, Fixtures.Identity, 200, 100);
        Assert.Near(0f, Vector4.Transform(new Vector4(-5, 0, 0, 1), rightClip).X, tolerance, "the left edge of the view is the middle of the target");
        Assert.Near(0.5f, Vector4.Transform(new Vector4(0, 0, 0, 1), rightClip).X, tolerance, "the middle of the view is the middle of the right half");
        Assert.Near(1f, Vector4.Transform(new Vector4(5, 0, 0, 1), rightClip).X, tolerance, "the right edge of the view is the right edge of the target");
        Assert.Near(0f, Vector4.Transform(new Vector4(0, 0, 0, 1), rightClip).Y, tolerance, "a full-height viewport keeps the vertical centre");

        // The bottom half: a 200 by 50 viewport, so the camera sees x in -20..20 and y in -5..5.
        var bottom = Camera.Orthographic(5);
        bottom.ViewportY = 0.5f;
        bottom.ViewportHeight = 0.5f;
        var bottomClip = SpriteBatcher.ClipMatrix(bottom, Fixtures.Identity, 200, 100);
        Assert.Near(0f, Vector4.Transform(new Vector4(0, 5, 0, 1), bottomClip).Y, tolerance, "the top of the view is the middle of the target");
        Assert.Near(-0.5f, Vector4.Transform(new Vector4(0, 0, 0, 1), bottomClip).Y, tolerance, "the middle of the view is the middle of the bottom half");
        Assert.Near(-1f, Vector4.Transform(new Vector4(0, -5, 0, 1), bottomClip).Y, tolerance, "the bottom of the view is the bottom of the target");

        // A camera over the whole target is not remapped: the clip matrix is the camera's own.
        var whole = Camera.Orthographic(5);
        Assert.Equal(CameraMath.ViewProjection(whole, Fixtures.Identity, 200, 100), SpriteBatcher.ClipMatrix(whole, Fixtures.Identity, 200, 100));
    }
}
