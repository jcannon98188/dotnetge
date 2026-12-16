using System;
using System.Collections.Generic;
using DotNetGE.Graphics.Assets;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Graphics.Cases;

/// <summary>The bytes of a baked Shader, the payload the dev launcher bakes and the Asset Service decodes (ADR 0009, ADR 0017).</summary>
public static class ShaderAssetCases
{
    /// <summary>Failing seeds, kept for ever as permanent regression cases.</summary>
    internal static readonly ulong[] RegressionSeeds = [];

    private static ShaderAsset Sample() => new(
    [
        new ShaderVariantModule("Dual", ["dual-source-blending"], [3, 2, 35, 7, 0, 0, 1, 0]),
        new ShaderVariantModule("Default", [], [3, 2, 35, 7, 4, 0, 0, 0]),
    ]);

    [Case]
    public static void A_baked_Shader_has_the_documented_layout()
    {
        var bytes = ShaderAssetFormat.Write(new ShaderAsset([new ShaderVariantModule("A", ["f"], [3, 2, 35, 7])]));

        // "DGSH", version 1, one Variant, name "A", one Feature "f", four bytes of SPIR-V.
        byte[] expected =
        [
            0x44, 0x47, 0x53, 0x48,
            1, 0, 0, 0,
            1, 0, 0, 0,
            1, 0, (byte)'A',
            1, 0, 0, 0,
            1, 0, (byte)'f',
            4, 0, 0, 0,
            3, 2, 35, 7,
        ];
        Assert.SequenceEqual(expected, bytes);
    }

    [Case]
    public static void Parsing_a_baked_Shader_returns_what_was_written_and_writes_the_same_bytes_again()
    {
        var bytes = ShaderAssetFormat.Write(Sample());
        var parsed = ShaderAssetFormat.Parse(bytes);

        Assert.Equal(2, parsed.Variants.Count);
        Assert.Equal("Dual", parsed.Variants[0].Name);
        Assert.SequenceEqual(["dual-source-blending"], parsed.Variants[0].Features);
        Assert.SequenceEqual<byte>([3, 2, 35, 7, 0, 0, 1, 0], parsed.Variants[0].Spirv.ToArray());
        Assert.Equal("Default", parsed.Variants[1].Name);
        Assert.Equal(0, parsed.Variants[1].Features.Count);
        Assert.SequenceEqual(bytes, ShaderAssetFormat.Write(parsed));
    }

    [Case]
    public static void A_Shader_selects_the_first_Variant_whose_Features_are_all_available()
    {
        var shader = Sample();

        Assert.Equal("Dual", shader.Select(new HashSet<string> { "dual-source-blending", "other" })!.Name);
        Assert.Equal("Default", shader.Select(new HashSet<string> { "other" })!.Name);
        Assert.Null(new ShaderAsset([new ShaderVariantModule("Only", ["f"], [3, 2, 35, 7])]).Select(new HashSet<string>()));
    }

    [Case]
    public static void Bytes_that_are_not_a_baked_Shader_are_refused_with_a_reason()
    {
        var good = ShaderAssetFormat.Write(Sample());

        for (var length = 0; length < good.Length; length++)
        {
            var cut = good.AsSpan(0, length).ToArray();
            Assert.Throws<ShaderFormatException>(() => ShaderAssetFormat.Parse(cut));
        }

        var wrongMagic = (byte[])good.Clone();
        wrongMagic[0] = (byte)'X';
        Assert.Throws<ShaderFormatException>(() => ShaderAssetFormat.Parse(wrongMagic));

        var wrongVersion = (byte[])good.Clone();
        wrongVersion[4] = 2;
        Assert.True(Assert.Throws<ShaderFormatException>(() => ShaderAssetFormat.Parse(wrongVersion)).Message.Contains("version 2", StringComparison.Ordinal));

        var trailing = new byte[good.Length + 1];
        good.CopyTo(trailing, 0);
        Assert.Throws<ShaderFormatException>(() => ShaderAssetFormat.Parse(trailing));
    }

    [Case]
    public static void Random_Shaders_survive_a_write_and_a_parse()
    {
        var seeds = new List<ulong>(RegressionSeeds);
        for (ulong seed = 1; seed <= 24; seed++)
        {
            seeds.Add(seed);
        }

        seeds.Add(CaseSeed.Use());
        foreach (var seed in seeds)
        {
            var random = new SeededRandom(seed);
            var variants = new List<ShaderVariantModule>();
            for (var v = 1 + random.NextInt(4); v > 0; v--)
            {
                var features = new List<string>();
                for (var f = random.NextInt(3); f > 0; f--)
                {
                    features.Add("feature-" + random.NextInt(20));
                }

                var spirv = new byte[4 * (1 + random.NextInt(40))];
                for (var i = 0; i < spirv.Length; i++)
                {
                    spirv[i] = (byte)random.NextInt(256);
                }

                variants.Add(new ShaderVariantModule("Variant" + variants.Count, features, spirv));
            }

            var original = new ShaderAsset(variants);
            var bytes = ShaderAssetFormat.Write(original);
            var parsed = ShaderAssetFormat.Parse(bytes);

            Assert.Equal(variants.Count, parsed.Variants.Count);
            for (var v = 0; v < variants.Count; v++)
            {
                Assert.Equal(variants[v].Name, parsed.Variants[v].Name);
                Assert.SequenceEqual(variants[v].Features, parsed.Variants[v].Features);
                Assert.SequenceEqual(variants[v].Spirv.ToArray(), parsed.Variants[v].Spirv.ToArray());
            }
        }
    }
}
