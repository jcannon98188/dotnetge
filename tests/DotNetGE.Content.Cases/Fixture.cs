using System;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Content.Build;

namespace DotNetGE.Content.Cases;

/// <summary>An importer that keeps the source bytes (so a round trip can compare them) and optionally stamps the Target Profile into the output.</summary>
internal sealed class TestImporter : IAssetImporter
{
    private readonly bool _stampProfile;

    public TestImporter(string kind, int version = 1, bool stampProfile = false)
    {
        Kind = kind;
        Version = version;
        _stampProfile = stampProfile;
    }

    public string Kind { get; }

    public int Version { get; }

    public byte[] Import(ImportContext context)
    {
        if (!_stampProfile)
        {
            return context.Source;
        }

        var stamp = Encoding.UTF8.GetBytes("[" + context.TargetProfile + "]");
        var output = new byte[stamp.Length + context.Source.Length];
        stamp.CopyTo(output, 0);
        context.Source.CopyTo(output, stamp.Length);
        return output;
    }
}

/// <summary>A small content folder the baker Cases share: a sprite sheet, a material that depends on it, a scene that only references it, and a sound.</summary>
internal static class Fixture
{
    public static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    public static byte[] Pattern(int length, int seed)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
        {
            bytes[i] = (byte)((i * 31) + seed);
        }

        return bytes;
    }

    public static List<ContentSource> Sources() =>
    [
        new ContentSource("textures/hero.png", Pattern(300, 1), "texture"),
        new ContentSource("materials/hero.material", Bytes("hero material"), "material", dataDependencies: ["textures/hero.png"]),
        new ContentSource("scenes/level1.scene", Bytes("level one"), "scene", referenceDependencies: ["materials/hero.material"]),
        new ContentSource("audio/hit.wav", Pattern(1000, 7), "sound"),
        new ContentSource("audio/music/theme.wav", Pattern(5000, 9), "sound"),
    ];

    public static List<AssetSetSource> Sets() =>
    [
        new AssetSetSource("boot.set", "// the first thing the game loads\ntextures/hero.png\n"),
        new AssetSetSource("level1.set", "scenes/level1.scene\naudio/\n"),
    ];

    public static BakeRequest Request(string profile = "win-x64", bool stampProfile = false, int engineVersionPatch = 0)
    {
        var request = new BakeRequest
        {
            TargetProfile = profile,
            EngineVersion = "0.1." + engineVersionPatch,
            BootSet = "boot.set",
        };
        request.Sources.AddRange(Sources());
        request.Sets.AddRange(Sets());
        request.Importers.Add(new TestImporter("texture", stampProfile: stampProfile));
        request.Importers.Add(new TestImporter("material"));
        request.Importers.Add(new TestImporter("scene"));
        request.Importers.Add(new TestImporter("sound", stampProfile: stampProfile));
        return request;
    }
}
