using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Graphics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Renderer2D.Cases;

/// <summary>
/// The edges of the drawing order (ADR 0010): sort layer, then far to near, then Entity, then the order the sprites came in. Each Case states the rule as a query over the same sprites
/// (a stable ordering written with LINQ) and compares the batcher's quads with it, over sprite counts large enough to take every path the batcher's sort has.
/// </summary>
public static class SpriteOrderingCases
{
    /// <summary>The depths that tell one float from another at the edges: both zeros, values a hair either side of zero and of one, and the extremes the camera still sees.</summary>
    private static readonly float[] EdgeDepths =
    [
        0f, -0f, 1e-40f, -1e-40f, 1e-30f, -1e-30f, 0.5f, -0.5f, 1f, MathF.BitIncrement(1f), MathF.BitDecrement(1f), 900f, -900f, 899.99994f, -899.99994f,
    ];

    private readonly record struct Spec(ulong Entity, int Layer, float Z, int Page);

    [Case]
    public static void Sprites_that_tie_on_layer_depth_and_entity_draw_in_the_order_they_came()
    {
        var rig = Fixtures.OnePage();
        var a = rig.Get("sprites/a");
        var specs = Enumerable.Range(0, 300).Select(_ => new Spec(7, 0, 0f, 0)).ToArray();

        var marks = Draw(new SpriteBatcher(), Fixtures.View(Camera.Orthographic(5)), specs, _ => a);

        Assert.SequenceEqual(Enumerable.Range(0, 300).Select(i => (float)i), marks);
    }

    [Case]
    public static void Sprites_level_in_layer_and_depth_draw_by_entity_over_thousands_of_sprites()
    {
        var rig = Fixtures.OnePage();
        var a = rig.Get("sprites/a");
        var rng = new SeededRandom(CaseSeed.Use());
        var specs = Enumerable.Range(0, 5000).Select(i => new Spec((ulong)rng.NextInt(1 << 20), 0, 0f, 0)).ToArray();

        var marks = Draw(new SpriteBatcher(), Fixtures.View(Camera.Orthographic(5)), specs, _ => a);

        Assert.SequenceEqual(Expected(specs), marks);
    }

    [Case]
    public static void Many_sprites_on_one_layer_draw_far_to_near_then_by_entity()
    {
        var rig = Fixtures.OnePage();
        var a = rig.Get("sprites/a");
        var rng = new SeededRandom(CaseSeed.Use());
        var specs = Enumerable.Range(0, 20000).Select(_ => new Spec(NextEntity(ref rng, 1), 0, NextDepth(ref rng), 0)).ToArray();

        var marks = Draw(new SpriteBatcher(), Fixtures.View(Camera.Orthographic(5)), specs, _ => a);

        Assert.SequenceEqual(Expected(specs), marks);
    }

    [Case]
    public static void Sprites_already_in_drawing_order_stay_in_it()
    {
        var rig = Fixtures.OnePage();
        var a = rig.Get("sprites/a");
        var rng = new SeededRandom(CaseSeed.Use());

        // Ascending by layer, then depth, then Entity, with runs that tie on all three so the input order is the last word.
        var specs = Enumerable.Range(0, 4000).Select(_ => new Spec((ulong)rng.NextInt(40), rng.NextInt(4) - 1, NextDepth(ref rng), 0))
            .OrderBy(s => s.Layer).ThenBy(s => s.Z).ThenBy(s => s.Entity).ToArray();

        var marks = Draw(new SpriteBatcher(), Fixtures.View(Camera.Orthographic(5)), specs, _ => a);

        Assert.SequenceEqual(Enumerable.Range(0, specs.Length).Select(i => (float)i), marks);
    }

    [Case]
    public static void Sprites_in_reverse_drawing_order_come_out_reversed()
    {
        var rig = Fixtures.OnePage();
        var a = rig.Get("sprites/a");
        var rng = new SeededRandom(CaseSeed.Use());

        // Every Entity is different, so no two sprites tie and the reverse of a sorted input is the whole answer.
        var sorted = Enumerable.Range(0, 4000).Select(i => new Spec((ulong)i * 3, rng.NextInt(4) - 1, NextDepth(ref rng), 0))
            .OrderBy(s => s.Layer).ThenBy(s => s.Z).ThenBy(s => s.Entity).ToArray();
        var specs = sorted.Reverse().ToArray();

        var marks = Draw(new SpriteBatcher(), Fixtures.View(Camera.Orthographic(5)), specs, _ => a);

        Assert.SequenceEqual(Enumerable.Range(0, specs.Length).Reverse().Select(i => (float)i), marks);
    }

    [Case]
    public static void Drawing_order_matches_an_independent_ordering_over_every_size_the_sort_has_a_path_for()
    {
        var rig = Fixtures.OnePage();
        var a = rig.Get("sprites/a");
        var rng = new SeededRandom(CaseSeed.Use());
        var batcher = new SpriteBatcher();

        // 0 and 1 draw nothing to order, 2 to 32 are few, 33 and up are many; the larger sizes make the passes of a radix sort over thousands of entries and over a multiple of its digit.
        foreach (var count in new[] { 0, 1, 2, 3, 31, 32, 33, 34, 100, 2047, 2048, 2049, 4096, 4097, 30000, 70000 })
        {
            // Four shapes of input: anything goes, one layer and one depth (Entity decides), a few layers with unique Entities in order, and wide layers and Entities.
            for (var shape = 0; shape < 4; shape++)
            {
                var specs = new Spec[count];
                for (var i = 0; i < count; i++)
                {
                    specs[i] = shape switch
                    {
                        0 => new Spec(NextEntity(ref rng, 1), rng.NextInt(5) - 2, NextDepth(ref rng), 0),
                        1 => new Spec((ulong)rng.NextInt(count + 1), 3, 0f, 0),
                        2 => new Spec((ulong)i + 1, rng.NextInt(3), EdgeDepths[rng.NextInt(EdgeDepths.Length)], 0),
                        _ => new Spec(rng.NextUInt64(), (int)rng.NextUInt64(), NextDepth(ref rng), 0),
                    };
                }

                var marks = Draw(batcher, Fixtures.View(Camera.Orthographic(5)), specs, _ => a);

                Assert.SequenceEqual(Expected(specs), marks, $"{count} sprites, shape {shape}");
            }
        }
    }

    [Case]
    public static void Batches_over_many_sprites_split_exactly_where_the_page_changes_in_drawing_order()
    {
        var rig = Fixtures.ThreePages();
        var pages = new[] { rig.Get("pages/a"), rig.Get("pages/b"), rig.Get("pages/c") };
        var rng = new SeededRandom(CaseSeed.Use());
        var batcher = new SpriteBatcher();

        foreach (var count in new[] { 1, 5, 40, 3000, 12000 })
        {
            // Pages chosen in runs (about one in four changes the page), so runs of a page are long enough to batch and short enough to split.
            var page = 0;
            var specs = new Spec[count];
            for (var i = 0; i < count; i++)
            {
                if (rng.NextInt(4) == 0)
                {
                    page = rng.NextInt(3);
                }

                specs[i] = new Spec(NextEntity(ref rng, 2), rng.NextInt(2), EdgeDepths[rng.NextInt(EdgeDepths.Length)], page);
            }

            var marks = Draw(batcher, Fixtures.View(Camera.Orthographic(5)), specs, s => pages[s.Page]);

            var expectedOrder = Order(specs);
            var expectedBatches = new List<SpriteBatch>();
            var first = 0;
            for (var i = 1; i <= expectedOrder.Count; i++)
            {
                if (i == expectedOrder.Count || specs[expectedOrder[i]].Page != specs[expectedOrder[first]].Page)
                {
                    var asset = pages[specs[expectedOrder[first]].Page];
                    expectedBatches.Add(new SpriteBatch(asset.Atlas, asset.Frame.Page, first, i - first));
                    first = i;
                }
            }

            Assert.SequenceEqual(expectedOrder.Select(i => (float)i), marks, $"{count} sprites");
            Assert.SequenceEqual(expectedBatches, batcher.Batches, $"{count} sprites");
        }
    }

    [Case]
    public static void A_sprite_whose_depth_is_not_a_number_draws_after_the_others_of_its_layer()
    {
        var rig = Fixtures.OnePage();
        var a = rig.Get("sprites/a");
        var batcher = new SpriteBatcher();

        // As float.CompareTo orders them a NaN is the smallest distance, so it is the nearest and the last drawn; two of them tie and keep their Entity order. A higher sort layer still draws after it.
        var count = batcher.Build(Fixtures.View(Camera.Orthographic(5)),
        [
            Fixtures.Candidate(a, 1, 0, 0, float.NaN, 1),
            Fixtures.Candidate(a, 2, 0, 0, 0, 2),
            Fixtures.Candidate(a, 3, 0, 0, float.NaN, 3, sortLayer: 1),
            Fixtures.Candidate(a, 4, 0, 0, -5, 4),
            Fixtures.Candidate(a, 0, 0, 0, float.NaN, 5),
        ]);

        Assert.Equal(5, count);
        Assert.SequenceEqual(new[] { 4f, 2f, 5f, 1f, 3f }, Fixtures.Marks(batcher));
    }

    /// <summary>The hot-path guarantee: once a batcher has sized its storage for a scene (and sorted one that needed the radix passes), building that scene again allocates not one byte.</summary>
    [Case(Name = "allocation-a-steady-state-build-allocates-nothing")]
    public static void A_steady_state_build_allocates_nothing()
    {
        var rig = Fixtures.ThreePages();
        var pages = new[] { rig.Get("pages/a"), rig.Get("pages/b"), rig.Get("pages/c") };
        var rng = new SeededRandom(CaseSeed.Use());
        var candidates = new SpriteCandidate[5000];
        for (var i = 0; i < candidates.Length; i++)
        {
            candidates[i] = Fixtures.Candidate(pages[rng.NextInt(3)], NextEntity(ref rng, 1), (i % 5) - 2, 0, NextDepth(ref rng), i, rng.NextInt(3));
        }

        var batcher = new SpriteBatcher();
        var view = Fixtures.View(Camera.Orthographic(5));
        for (var i = 0; i < 5; i++)
        {
            batcher.Build(view, candidates);
        }

        var allocated = 0L;
        var lumps = new List<string>();
        for (var i = 0; i < 50; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            batcher.Build(view, candidates);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            allocated += bytes;
            if (bytes > 0 && lumps.Count < 12)
            {
                lumps.Add($"{i}:{bytes}");
            }
        }

        Assert.Equal(0L, allocated, $"Bytes allocated by 50 builds of 5,000 sprites after warm-up (build:bytes) {string.Join(' ', lumps)}.");
    }

    private static List<float> Draw(SpriteBatcher batcher, SpriteCameraView view, Spec[] specs, Func<Spec, SpriteAsset> asset)
    {
        var candidates = new SpriteCandidate[specs.Length];
        for (var i = 0; i < specs.Length; i++)
        {
            // The sprite's place in the input is its mark; x only moves it about inside the view.
            candidates[i] = Fixtures.Candidate(asset(specs[i]), specs[i].Entity, (i % 5) - 2, 0, specs[i].Z, i, specs[i].Layer);
        }

        var count = batcher.Build(view, candidates);
        Assert.Equal(specs.Length, count, "every sprite is inside the view");
        return Fixtures.Marks(batcher);
    }

    /// <summary>The input positions in drawing order, as a query: layer, then depth smaller (farther) first, then Entity; <see cref="Enumerable.OrderBy{TSource,TKey}(IEnumerable{TSource},Func{TSource,TKey})"/> is stable, so what ties on all three stays in input order.</summary>
    private static List<int> Order(Spec[] specs) =>
        Enumerable.Range(0, specs.Length).OrderBy(i => specs[i].Layer).ThenBy(i => specs[i].Z).ThenBy(i => specs[i].Entity).ToList();

    private static IEnumerable<float> Expected(Spec[] specs) => Order(specs).Select(i => (float)i);

    private static float NextDepth(ref SeededRandom rng) =>
        rng.NextInt(3) == 0 ? EdgeDepths[rng.NextInt(EdgeDepths.Length)] : (float)((rng.NextDouble() * 1800) - 900);

    /// <summary>An Entity value from a small set (so many tie) or any 64 bits, by <paramref name="wide"/> in three.</summary>
    private static ulong NextEntity(ref SeededRandom rng, int wide) => rng.NextInt(3) < wide ? rng.NextUInt64() : (ulong)rng.NextInt(50);
}
