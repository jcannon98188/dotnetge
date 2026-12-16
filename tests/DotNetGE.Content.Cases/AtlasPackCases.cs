using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Content.Build;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>The atlas packer (ADR 0023): pages no larger than the limit, frames block-aligned and padded, trimmed, bled or not, and the same bytes whatever the order of the inputs.</summary>
public static class AtlasPackCases
{
    private static RgbaImage Solid(int width, int height, byte r, byte g, byte b, byte a = 255)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            pixels[i * 4] = r;
            pixels[(i * 4) + 1] = g;
            pixels[(i * 4) + 2] = b;
            pixels[(i * 4) + 3] = a;
        }

        return new RgbaImage(width, height, pixels);
    }

    /// <summary>An image with a distinct value in every texel, so a copy that lands one texel off is noticed.</summary>
    private static RgbaImage Gradient(int width, int height, int salt)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = ((y * width) + x) * 4;
                pixels[i] = (byte)((x * 7) + salt);
                pixels[i + 1] = (byte)((y * 11) + salt);
                pixels[i + 2] = (byte)(((x + y) * 3) + salt);
                pixels[i + 3] = 255;
            }
        }

        return new RgbaImage(width, height, pixels);
    }

    private static int Texel(RgbaImage image, int x, int y, int channel) => image.Pixels[(((y * image.Width) + x) * 4) + channel];

    private static int RoundUp(int value, int multiple) => ((value + multiple - 1) / multiple) * multiple;

    private static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;

    [Case]
    public static void Packed_frames_stay_inside_their_page_apart_from_each_other_and_on_the_alignment_grid()
    {
        var seed = CaseSeed.Use();
        var rng = new SeededRandom(seed);
        for (var trial = 0; trial < 40; trial++)
        {
            var options = new AtlasPackOptions { MaxSize = 256, Padding = rng.NextInt(4), Alignment = rng.NextInt(2) == 0 ? 1 : 4, Trim = false };
            var inputs = new List<AtlasImage>();
            var count = 1 + rng.NextInt(40);
            for (var i = 0; i < count; i++)
            {
                inputs.Add(new AtlasImage("sprite" + i, Solid(1 + rng.NextInt(60), 1 + rng.NextInt(60), (byte)i, 2, 3)));
            }

            var atlas = AtlasPacker.Pack(inputs, options);

            Assert.Equal(count, atlas.Frames.Count, $"every input is packed (trial {trial}, seed {seed})");
            foreach (var page in atlas.Pages)
            {
                Assert.True(page.Width <= options.MaxSize && page.Height <= options.MaxSize, $"page {page.Width}x{page.Height} exceeds {options.MaxSize} (trial {trial}, seed {seed})");
                Assert.True(IsPowerOfTwo(page.Width) && IsPowerOfTwo(page.Height), $"page {page.Width}x{page.Height} is not a power of two (trial {trial}, seed {seed})");
                Assert.True(page.Width % 4 == 0 && page.Height % 4 == 0, "a page holds whole 4x4 blocks");
            }

            foreach (var frame in atlas.Frames)
            {
                var page = atlas.Pages[frame.Page];
                Assert.True(frame.X >= options.Padding && frame.Y >= options.Padding, $"{frame.Name} leaves no room for its padding (trial {trial}, seed {seed})");
                Assert.True(frame.X + frame.Width + options.Padding <= page.Width && frame.Y + frame.Height + options.Padding <= page.Height, $"{frame.Name} runs off its page (trial {trial}, seed {seed})");
                Assert.Equal(0, (frame.X - options.Padding) % options.Alignment, $"{frame.Name}: the frame's slot starts on the block grid (trial {trial}, seed {seed})");
                Assert.Equal(0, (frame.Y - options.Padding) % options.Alignment, $"{frame.Name}: the frame's slot starts on the block grid (trial {trial}, seed {seed})");
            }

            for (var a = 0; a < atlas.Frames.Count; a++)
            {
                for (var b = a + 1; b < atlas.Frames.Count; b++)
                {
                    var fa = atlas.Frames[a];
                    var fb = atlas.Frames[b];
                    if (fa.Page != fb.Page)
                    {
                        continue;
                    }

                    // The padding of one frame never touches the content of another: the slots (content plus padding, rounded up to the grid) are disjoint.
                    var aw = RoundUp(fa.Width + (2 * options.Padding), options.Alignment);
                    var ah = RoundUp(fa.Height + (2 * options.Padding), options.Alignment);
                    var bw = RoundUp(fb.Width + (2 * options.Padding), options.Alignment);
                    var bh = RoundUp(fb.Height + (2 * options.Padding), options.Alignment);
                    var apart = fa.X - options.Padding + aw <= fb.X - options.Padding
                        || fb.X - options.Padding + bw <= fa.X - options.Padding
                        || fa.Y - options.Padding + ah <= fb.Y - options.Padding
                        || fb.Y - options.Padding + bh <= fa.Y - options.Padding;
                    Assert.True(apart, $"{fa.Name} and {fb.Name} overlap on page {fa.Page} (trial {trial}, seed {seed})");
                }
            }
        }
    }

    [Case]
    public static void Every_frame_holds_its_source_pixels_where_the_frame_says()
    {
        var inputs = new List<AtlasImage>();
        for (var i = 0; i < 12; i++)
        {
            inputs.Add(new AtlasImage("img" + i, Gradient(5 + (i * 3), 9 + (i * 2), i * 13)));
        }

        var atlas = AtlasPacker.Pack(inputs, new AtlasPackOptions { MaxSize = 128, Padding = 1, Alignment = 4, Trim = false });

        foreach (var input in inputs)
        {
            var frame = atlas.Frames.Single(f => f.Name == input.Name);
            Assert.Equal(input.Image.Width, frame.Width, input.Name);
            Assert.Equal(input.Image.Height, frame.Height, input.Name);
            Assert.Equal(0, frame.TrimX);
            Assert.Equal(0, frame.TrimY);
            Assert.Equal(input.Image.Width, frame.OriginalWidth);
            Assert.Equal(input.Image.Height, frame.OriginalHeight);
            var page = atlas.Pages[frame.Page];
            for (var y = 0; y < frame.Height; y++)
            {
                for (var x = 0; x < frame.Width; x++)
                {
                    for (var c = 0; c < 4; c++)
                    {
                        Assert.Equal(Texel(input.Image, x, y, c), Texel(page, frame.X + x, frame.Y + y, c), $"{input.Name} texel ({x}, {y}) channel {c}");
                    }
                }
            }
        }
    }

    [Case]
    public static void Transparent_borders_are_trimmed_and_recorded_so_the_original_can_be_rebuilt()
    {
        // A 10 by 8 image whose only opaque texels are the 3 by 2 block at (4, 3).
        var pixels = new byte[10 * 8 * 4];
        for (var y = 3; y < 5; y++)
        {
            for (var x = 4; x < 7; x++)
            {
                var i = ((y * 10) + x) * 4;
                pixels[i] = (byte)(10 * x);
                pixels[i + 1] = (byte)(10 * y);
                pixels[i + 3] = 200;
            }
        }

        var atlas = AtlasPacker.Pack([new AtlasImage("padded", new RgbaImage(10, 8, pixels))], new AtlasPackOptions { MaxSize = 64, Padding = 1, Alignment = 1, Trim = true });

        var frame = atlas.Frames.Single();
        Assert.Equal(3, frame.Width, "trimmed width");
        Assert.Equal(2, frame.Height, "trimmed height");
        Assert.Equal(4, frame.TrimX, "offset of the trimmed block inside the original");
        Assert.Equal(3, frame.TrimY);
        Assert.Equal(10, frame.OriginalWidth);
        Assert.Equal(8, frame.OriginalHeight);
        Assert.Equal(40, Texel(atlas.Pages[0], frame.X, frame.Y, 0), "the first opaque texel is the block's corner");
        Assert.Equal(60, Texel(atlas.Pages[0], frame.X + 2, frame.Y + 1, 0));
    }

    [Case]
    public static void A_fully_transparent_image_keeps_a_single_transparent_texel()
    {
        var atlas = AtlasPacker.Pack([new AtlasImage("empty", Solid(6, 6, 9, 9, 9, 0))], new AtlasPackOptions { MaxSize = 64, Padding = 0, Alignment = 1, Trim = true });

        var frame = atlas.Frames.Single();
        Assert.Equal(1, frame.Width);
        Assert.Equal(1, frame.Height);
        Assert.Equal(6, frame.OriginalWidth);
        Assert.Equal(0, Texel(atlas.Pages[0], frame.X, frame.Y, 3), "still transparent");
    }

    [Case]
    public static void Bleed_extends_the_edge_texels_into_the_padding_and_without_it_the_padding_is_transparent()
    {
        var source = Gradient(4, 3, 40);

        var bled = AtlasPacker.Pack([new AtlasImage("a", source)], new AtlasPackOptions { MaxSize = 64, Padding = 2, Alignment = 1, Trim = false, Bleed = true });
        var clear = AtlasPacker.Pack([new AtlasImage("a", source)], new AtlasPackOptions { MaxSize = 64, Padding = 2, Alignment = 1, Trim = false, Bleed = false });

        var f = bled.Frames.Single();
        var page = bled.Pages[0];
        for (var c = 0; c < 4; c++)
        {
            Assert.Equal(Texel(source, 0, 0, c), Texel(page, f.X - 2, f.Y - 2, c), $"the top-left padding corner takes the corner texel, channel {c}");
            Assert.Equal(Texel(source, 3, 0, c), Texel(page, f.X + 3 + 2, f.Y - 1, c), $"the padding right of the top row takes that row's last texel, channel {c}");
            Assert.Equal(Texel(source, 1, 2, c), Texel(page, f.X + 1, f.Y + 2 + 2, c), $"the padding below the bottom row takes that texel, channel {c}");
        }

        var g = clear.Frames.Single();
        var clearPage = clear.Pages[0];
        for (var c = 0; c < 4; c++)
        {
            Assert.Equal(0, Texel(clearPage, g.X - 1, g.Y - 1, c), $"transparent padding, channel {c}");
            Assert.Equal(0, Texel(clearPage, g.X + 4, g.Y + 1, c), $"transparent padding, channel {c}");
        }
    }

    [Case]
    public static void The_same_images_in_any_order_pack_to_the_same_bytes()
    {
        var seed = CaseSeed.Use();
        var rng = new SeededRandom(seed);
        var inputs = new List<AtlasImage>();
        for (var i = 0; i < 25; i++)
        {
            inputs.Add(new AtlasImage("img" + i.ToString("D2"), Gradient(3 + rng.NextInt(40), 3 + rng.NextInt(40), i * 7)));
        }

        var options = new AtlasPackOptions { MaxSize = 128, Padding = 2, Alignment = 4, Trim = true, Bleed = true };
        var reference = AtlasPacker.Pack(inputs, options);
        for (var round = 0; round < 5; round++)
        {
            var shuffled = inputs.ToArray();
            for (var i = shuffled.Length - 1; i > 0; i--)
            {
                var j = rng.NextInt(i + 1);
                (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
            }

            var again = AtlasPacker.Pack(shuffled, options);

            Assert.Equal(reference.Pages.Count, again.Pages.Count, $"pages (seed {seed}, round {round})");
            for (var p = 0; p < reference.Pages.Count; p++)
            {
                Assert.True(reference.Pages[p].Pixels.AsSpan().SequenceEqual(again.Pages[p].Pixels), $"page {p} differs (seed {seed}, round {round})");
            }

            var expected = reference.Frames.Select(f => $"{f.Name}@{f.Page}:{f.X},{f.Y}").ToArray();
            var actual = again.Frames.Select(f => $"{f.Name}@{f.Page}:{f.X},{f.Y}").ToArray();
            Assert.SequenceEqual(expected, actual, $"frames (seed {seed}, round {round})");
        }
    }

    [Case]
    public static void Images_that_do_not_fit_one_page_spill_onto_more_pages_and_one_that_never_fits_is_named()
    {
        var inputs = Enumerable.Range(0, 9).Select(i => new AtlasImage("big" + i, Solid(60, 60, (byte)i, 0, 0))).ToArray();

        var atlas = AtlasPacker.Pack(inputs, new AtlasPackOptions { MaxSize = 128, Padding = 0, Alignment = 1, Trim = false });

        Assert.True(atlas.Pages.Count >= 3, $"nine 60x60 images need at least three 128x128 pages, got {atlas.Pages.Count}");
        Assert.Equal(9, atlas.Frames.Count);

        var tooBig = Assert.Throws<AtlasException>(() => AtlasPacker.Pack([new AtlasImage("huge", Solid(200, 10, 1, 1, 1))], new AtlasPackOptions { MaxSize = 128, Padding = 1, Alignment = 1, Trim = false }));
        Assert.True(tooBig.Message.Contains("huge", StringComparison.Ordinal) && tooBig.Message.Contains("128", StringComparison.Ordinal), tooBig.Message);
    }

    [Case]
    public static void Two_images_with_one_name_are_refused()
    {
        var error = Assert.Throws<AtlasException>(() => AtlasPacker.Pack([new AtlasImage("same", Solid(2, 2, 1, 1, 1)), new AtlasImage("same", Solid(3, 3, 2, 2, 2))], new AtlasPackOptions()));

        Assert.True(error.Message.Contains("same", StringComparison.Ordinal), error.Message);
    }
}
