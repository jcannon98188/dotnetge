using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Graphics;

namespace DotNetGE.Content.Build;

/// <summary>Reads the content folder for the atlas importer, which needs the images an <c>.atlas</c> lists as well as the <c>.atlas</c> itself.</summary>
public interface ISourceFiles
{
    /// <summary>The bytes of the file at <paramref name="path"/> (relative to the content folder, forward slashes), or null when there is none.</summary>
    byte[]? Read(string path);

    /// <summary>The paths of every file beneath <paramref name="folder"/> (a path ending in <c>/</c>), at any depth. An empty list when there are none.</summary>
    IReadOnlyList<string> List(string folder);
}

/// <summary>One image an atlas lists: its sprite name and where it lives.</summary>
internal sealed class AtlasImageRef
{
    public AtlasImageRef(string name, string path)
    {
        Name = name;
        Path = path;
    }

    public string Name { get; }

    public string Path { get; }
}

/// <summary>
/// The importer of <c>atlas</c> Assets (ADR 0023): reads the <c>.atlas</c> file and the PNGs it lists, packs them into pages for the Target Profile, bakes each page like
/// a texture (in the profile's one block format, or uncompressed) and writes the pages and the frames. The same atlas, images and profile give the same bytes.
/// </summary>
public sealed class AtlasImporter : IAssetImporter
{
    private readonly ISourceFiles _files;

    /// <summary>Creates the importer over the content folder the atlas's images are read from.</summary>
    public AtlasImporter(ISourceFiles files)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
    }

    /// <inheritdoc />
    public string Kind => "atlas";

    /// <inheritdoc />
    public int Version => 1;

    /// <inheritdoc />
    public byte[] Import(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var definition = AtlasDefinition.Parse(AtlasSources.Text(context.Source));
        var refs = AtlasSources.ResolveImages(definition, _files);
        AtlasSources.CheckSprites(definition, refs);

        var images = new List<AtlasImage>();
        foreach (var image in refs)
        {
            var bytes = _files.Read(image.Path) ?? throw new AtlasException("The image '" + image.Path + "' disappeared while the atlas was being baked.");
            try
            {
                images.Add(new AtlasImage(image.Name, PngDecoder.Decode(bytes)));
            }
            catch (InvalidDataException exception)
            {
                throw new AtlasException("The image '" + image.Path + "' cannot be read: " + exception.Message);
            }
        }

        var smooth = definition.Preset == AtlasPreset.Smooth;
        var blocks = context.TextureCompression.Equals(TextureCompression.BC);
        var packed = AtlasPacker.Pack(images, new AtlasPackOptions
        {
            MaxSize = definition.MaxSize,
            Padding = definition.Padding ?? (smooth ? 2 : 1),
            Alignment = blocks ? 4 : 1,
            Trim = true,
            Bleed = smooth,
        });

        var pageSettings = new TextureImportSettings { Usage = TextureUsage.Color, GenerateMips = smooth, Srgb = true };
        var pages = new List<byte[]>();
        foreach (var page in packed.Pages)
        {
            pages.Add(TextureImporter.Bake(page, pageSettings, context.TextureCompression));
        }

        var frames = new List<AtlasFrameData>();
        foreach (var frame in packed.Frames)
        {
            if (!definition.Sprites.TryGetValue(frame.Name, out var settings))
            {
                settings = new AtlasSpriteSettings();
            }

            frames.Add(new AtlasFrameData(
                frame.Name, frame.Page, frame.X, frame.Y, frame.Width, frame.Height, frame.TrimX, frame.TrimY, frame.OriginalWidth, frame.OriginalHeight,
                settings.PivotX, settings.PivotY, settings.BorderLeft, settings.BorderTop, settings.BorderRight, settings.BorderBottom));
        }

        return AtlasFormat.WriteAtlas(new AtlasData(smooth ? AtlasPresetKind.Smooth : AtlasPresetKind.Pixel, pages, frames));
    }
}

/// <summary>
/// The importer of <c>sprite</c> Assets: a sprite is a sub-asset of its atlas (<c>hud.atlas#ui/heart</c>), and its baked bytes are only the name of its frame; the
/// runtime reads the frame from the atlas the sprite depends on. <see cref="AtlasSources.Expand"/> makes the sources.
/// </summary>
public sealed class SpriteImporter : IAssetImporter
{
    /// <inheritdoc />
    public string Kind => "sprite";

    /// <inheritdoc />
    public int Version => 1;

    /// <inheritdoc />
    public byte[] Import(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        if (string.IsNullOrEmpty(context.Fragment))
        {
            throw new AtlasException("The sprite '" + context.Path + "' has no frame name; a sprite is a sub-asset of an atlas, written atlas#name.");
        }

        return AtlasFormat.WriteSprite(context.Fragment!);
    }
}

/// <summary>Turns an <c>.atlas</c> file into the Assets it bakes to: the atlas and one sprite per image it lists.</summary>
public static class AtlasSources
{
    /// <summary>
    /// The sources of an atlas: the <c>atlas</c> Asset at <paramref name="atlasPath"/> and a <c>sprite</c> Asset <c>atlasPath#name</c> for every image, each depending on the
    /// atlas, and the atlas refers to its sprites so that a Set naming the atlas holds them. Add them all to <see cref="BakeRequest.Sources"/>, with an
    /// <see cref="AtlasImporter"/> and a <see cref="SpriteImporter"/>. The atlas source ends with a digest of the images, so changing an image changes the build.
    /// </summary>
    /// <exception cref="AtlasException">The definition is invalid or lists an image that does not exist.</exception>
    public static IReadOnlyList<ContentSource> Expand(string atlasPath, byte[] atlasBytes, ISourceFiles files)
    {
        if (atlasPath is null)
        {
            throw new ArgumentNullException(nameof(atlasPath));
        }

        if (atlasBytes is null)
        {
            throw new ArgumentNullException(nameof(atlasBytes));
        }

        if (files is null)
        {
            throw new ArgumentNullException(nameof(files));
        }

        var definition = AtlasDefinition.Parse(Text(atlasBytes));
        var refs = ResolveImages(definition, files);
        CheckSprites(definition, refs);

        var path = AssetIdentity.Normalize(atlasPath);
        var sprites = new List<string>();
        foreach (var image in refs)
        {
            sprites.Add(path + AssetIdentity.FragmentSeparator + image.Name);
        }

        var source = new List<byte>(atlasBytes);
        source.AddRange(Encoding.UTF8.GetBytes("\n// images " + Digest(refs, files) + "\n"));
        var result = new List<ContentSource> { new ContentSource(atlasPath, source.ToArray(), "atlas", referenceDependencies: sprites) };
        foreach (var image in refs)
        {
            result.Add(new ContentSource(atlasPath, new byte[0], "sprite", dataDependencies: new[] { path }, fragment: image.Name));
        }

        return result;
    }

    internal static string Text(byte[] bytes) => new UTF8Encoding(false).GetString(bytes);

    /// <summary>The images the atlas lists, folders expanded, each once, in ordinal order of their names.</summary>
    internal static List<AtlasImageRef> ResolveImages(AtlasDefinition definition, ISourceFiles files)
    {
        var byPath = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in definition.Images)
        {
            var normalized = AssetIdentity.Normalize(entry);
            if (entry.EndsWith("/", StringComparison.Ordinal))
            {
                var found = 0;
                foreach (var path in files.List(normalized.EndsWith("/", StringComparison.Ordinal) ? normalized : normalized + "/"))
                {
                    if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    {
                        byPath[AssetIdentity.Normalize(path)] = path;
                        found++;
                    }
                }

                if (found == 0)
                {
                    throw new AtlasException("The atlas lists the folder '" + entry + "', which holds no PNG images.");
                }
            }
            else
            {
                if (files.Read(normalized) is null)
                {
                    throw new AtlasException("The atlas lists the image '" + entry + "', which does not exist in the content folder.");
                }

                byPath[normalized] = normalized;
            }
        }

        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var result = new List<AtlasImageRef>();
        foreach (var pair in byPath)
        {
            var name = pair.Key.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? pair.Key.Substring(0, pair.Key.Length - 4) : pair.Key;
            if (names.TryGetValue(name, out var other))
            {
                throw new AtlasException("The images '" + other + "' and '" + pair.Key + "' have one sprite name, '" + name + "'.");
            }

            names.Add(name, pair.Key);
            result.Add(new AtlasImageRef(name, pair.Value));
        }

        result.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return result;
    }

    /// <summary>Refuses settings for a sprite the atlas does not have: a typo would otherwise be silently ignored.</summary>
    internal static void CheckSprites(AtlasDefinition definition, List<AtlasImageRef> images)
    {
        foreach (var name in definition.Sprites.Keys)
        {
            var found = false;
            foreach (var image in images)
            {
                if (string.Equals(image.Name, name, StringComparison.Ordinal))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                throw new AtlasException("The atlas has settings for the sprite '" + name + "', but none of its images has that name.");
            }
        }
    }

    /// <summary>A 64-bit FNV-1a hash of every image's path and bytes, as hex.</summary>
    private static string Digest(List<AtlasImageRef> images, ISourceFiles files)
    {
        var hash = 14695981039346656037UL;
        foreach (var image in images)
        {
            foreach (var c in image.Path)
            {
                hash = (hash ^ c) * 1099511628211UL;
            }

            var bytes = files.Read(image.Path) ?? new byte[0];
            hash = (hash ^ (ulong)bytes.Length) * 1099511628211UL;
            foreach (var b in bytes)
            {
                hash = (hash ^ b) * 1099511628211UL;
            }
        }

        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }
}
