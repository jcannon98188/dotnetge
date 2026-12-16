using System;
using System.IO;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>How far one picture is from another.</summary>
internal readonly record struct ImageDiff(int Width, int Height, int Differing, int MaxDelta, int FirstX, int FirstY)
{
    /// <summary>The fraction of texels that differ by more than the channel tolerance.</summary>
    public double Fraction => (double)Differing / (Width * Height);

    /// <summary>Compares two same-sized RGBA8 pictures; a texel differs when any channel is more than <paramref name="channelTolerance"/> apart.</summary>
    public static ImageDiff Compare(int width, int height, ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, int channelTolerance)
    {
        var differing = 0;
        var max = 0;
        int firstX = -1, firstY = -1;
        for (var texel = 0; texel < width * height; texel++)
        {
            var texelMax = 0;
            for (var channel = 0; channel < 4; channel++)
            {
                texelMax = Math.Max(texelMax, Math.Abs(expected[texel * 4 + channel] - actual[texel * 4 + channel]));
            }

            max = Math.Max(max, texelMax);
            if (texelMax > channelTolerance)
            {
                if (differing == 0)
                {
                    firstX = texel % width;
                    firstY = texel / width;
                }

                differing++;
            }
        }

        return new ImageDiff(width, height, differing, max, firstX, firstY);
    }

    /// <summary>A picture that is white where the pictures differ by more than the channel tolerance and black elsewhere, for a reviewer to look at.</summary>
    public static byte[] Mask(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, int channelTolerance)
    {
        var mask = new byte[expected.Length];
        for (var texel = 0; texel < expected.Length / 4; texel++)
        {
            var texelMax = 0;
            for (var channel = 0; channel < 4; channel++)
            {
                texelMax = Math.Max(texelMax, Math.Abs(expected[texel * 4 + channel] - actual[texel * 4 + channel]));
            }

            var value = (byte)(texelMax > channelTolerance ? 255 : 0);
            mask[texel * 4] = value;
            mask[texel * 4 + 1] = value;
            mask[texel * 4 + 2] = value;
            mask[texel * 4 + 3] = 255;
        }

        return mask;
    }
}

/// <summary>
/// The goldens (ADR 0020): pictures the Vulkan reference Backend made, committed under <c>goldens</c>, that the image Cases compare against within a named per-scene tolerance.
/// A golden is never updated silently: the only writer is the <c>record-goldens</c> command of the Cases Host, run by a person, whose diff a reviewer reads.
/// </summary>
public static class Goldens
{
    /// <summary>The path of a scene's golden.</summary>
    internal static string PathOf(Scene scene) => Path.Combine(ImageRepo.Project, "goldens", scene.Name + ".png");

    /// <summary>Asserts that <paramref name="pixels"/> matches the scene's golden within the scene's named tolerances; leaves the actual picture and a difference mask in <c>artifacts/images</c> when it does not.</summary>
    internal static void AssertMatches(Scene scene, byte[] pixels, ImageContext context, ToleranceFile tolerances, string tolerancePrefix = "")
    {
        var path = PathOf(scene);
        if (!File.Exists(path))
        {
            Assert.Fail($"{scene.Name}: there is no golden at {path}. Record one with: dotnet run --project tests/DotNetGE.Images.Cases.Host -- record-goldens");
        }

        var (width, height, golden) = Png.Decode(File.ReadAllBytes(path));
        Assert.True(width == scene.Width && height == scene.Height, $"{scene.Name}: the golden is {width} by {height} but the scene is {scene.Width} by {scene.Height}");

        var channelTolerance = (int)tolerances[tolerancePrefix + scene.Name + "-channel"];
        var fractionTolerance = tolerances[tolerancePrefix + scene.Name + "-edge-fraction"];
        var diff = ImageDiff.Compare(width, height, golden, pixels, channelTolerance);
        if (diff.Fraction > fractionTolerance)
        {
            Directory.CreateDirectory(ImageRepo.Artifacts);
            File.WriteAllBytes(Path.Combine(ImageRepo.Artifacts, scene.Name + ".actual.png"), Png.Encode(width, height, pixels));
            File.WriteAllBytes(Path.Combine(ImageRepo.Artifacts, scene.Name + ".diff.png"), Png.Encode(width, height, ImageDiff.Mask(golden, pixels, channelTolerance)));
            Assert.Fail(
                $"{scene.Name}: {diff.Differing} of {width * height} texels ({diff.Fraction:P2}) differ from the golden by more than {channelTolerance} per channel, " +
                $"above the tolerance '{tolerancePrefix}{scene.Name}-edge-fraction' of {fractionTolerance:P2}; largest difference {diff.MaxDelta}, first at ({diff.FirstX}, {diff.FirstY}); adapter {context.Adapter.Name}. " +
                $"The actual picture and the difference are in {ImageRepo.Artifacts}.");
        }
    }

    /// <summary>The <c>record-goldens</c> command: renders every scene on the chosen adapter, or only the scenes named, and writes the goldens.</summary>
    public static int Record(TextWriter output, params string[] only)
    {
        using var context = ImageContext.Open();
        output.WriteLine($"Recording goldens on {context.Adapter.Name} ({context.Adapter.Kind}).");
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(Scenes.All[0]))!);
        foreach (var scene in Scenes.All)
        {
            if (only.Length > 0 && Array.IndexOf(only, scene.Name) < 0)
            {
                continue;
            }

            var pixels = scene.Render(context);
            File.WriteAllBytes(PathOf(scene), Png.Encode(scene.Width, scene.Height, pixels));
            output.WriteLine($"Wrote {PathOf(scene)}.");
        }

        return 0;
    }
}
