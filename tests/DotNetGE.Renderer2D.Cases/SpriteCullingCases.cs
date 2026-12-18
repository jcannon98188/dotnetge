using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Graphics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Renderer2D.Cases;

/// <summary>A sprite is drawn unless all four corners of its quad are beyond one plane of the view volume (ADR 0010); this holds the rule against a corner-by-corner test written with whole matrices.</summary>
public static class SpriteCullingCases
{
    [Case]
    public static void Culling_matches_a_corner_by_corner_test_in_clip_space_for_placed_turned_and_scaled_sprites()
    {
        var rig = Fixtures.OnePage();
        var assets = new[] { rig.Get("sprites/a"), rig.Get("sprites/b"), rig.Get("sprites/c") };
        var rng = new SeededRandom(CaseSeed.Use());
        var camera = Camera.Orthographic(5);
        var viewProjection = CameraMath.ViewProjection(camera, Fixtures.Identity, 200, 100);
        var batcher = new SpriteBatcher();
        const float margin = 1e-3f;
        var drawn = 0;
        var culled = 0;

        for (var trial = 0; trial < 12; trial++)
        {
            var candidates = new SpriteCandidate[1500];
            for (var i = 0; i < candidates.Length; i++)
            {
                var scale = 0.25f + (float)(rng.NextDouble() * 3);
                var model = Matrix4x4.CreateScale(scale)
                    * Matrix4x4.CreateRotationZ((float)(rng.NextDouble() * Math.Tau))
                    * Matrix4x4.CreateTranslation((float)((rng.NextDouble() * 60) - 30), (float)((rng.NextDouble() * 40) - 20), (float)((rng.NextDouble() * 2600) - 1300));
                var flags = (SpriteFlags)rng.NextInt(4);
                candidates[i] = new SpriteCandidate((ulong)i, model, assets[rng.NextInt(3)], new Vector4(i, 0, 0, 1), 0, 0, flags, 1 + rng.NextInt(8));
            }

            batcher.Build(Fixtures.View(camera), candidates);
            var shown = new HashSet<int>();
            foreach (var mark in Fixtures.Marks(batcher))
            {
                shown.Add((int)mark);
            }

            for (var i = 0; i < candidates.Length; i++)
            {
                var candidate = candidates[i];
                var rect = SpriteBatcher.QuadRect(candidate.Asset.Frame, candidate.PixelsPerUnit, candidate.Flags);
                var toClip = candidate.World * viewProjection;
                var beyond = new float[6][];
                for (var plane = 0; plane < 6; plane++)
                {
                    beyond[plane] = new float[4];
                }

                for (var corner = 0; corner < 4; corner++)
                {
                    var clip = Vector4.Transform(new Vector4((corner & 1) == 0 ? rect.X : rect.Z, (corner & 2) == 0 ? rect.Y : rect.W, 0, 1), toClip);
                    beyond[0][corner] = -clip.W - clip.X;
                    beyond[1][corner] = clip.X - clip.W;
                    beyond[2][corner] = -clip.W - clip.Y;
                    beyond[3][corner] = clip.Y - clip.W;
                    beyond[4][corner] = -clip.Z;
                    beyond[5][corner] = clip.Z - clip.W;
                }

                var surelyOutside = false;
                var maybeOutside = false;
                foreach (var distances in beyond)
                {
                    surelyOutside |= Array.TrueForAll(distances, d => d > margin);
                    maybeOutside |= Array.TrueForAll(distances, d => d > -margin);
                }

                var isShown = shown.Contains(i);
                Assert.False(isShown && surelyOutside, $"trial {trial} sprite {i} is wholly beyond a plane and was drawn");
                Assert.False(!isShown && !maybeOutside, $"trial {trial} sprite {i} reaches into the view and was left out");
                drawn += isShown ? 1 : 0;
                culled += isShown ? 0 : 1;
            }
        }

        Assert.True(drawn > 1000 && culled > 1000, $"the inputs had to be both drawn and culled in numbers (drawn {drawn}, culled {culled})");
    }
}
