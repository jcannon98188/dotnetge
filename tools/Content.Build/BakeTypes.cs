using System;
using System.Collections.Generic;
using System.IO;

namespace DotNetGE.Content.Build;

/// <summary>
/// Turns one source file of a kind into the bytes the runtime loader of that kind reads, for one Target Profile (ADR 0017: importers run at build time and
/// may use any library; the runtime loaders are AOT-safe). An importer must be a pure function of its context, or the same inputs will not bake to the
/// same bytes.
/// </summary>
public interface IAssetImporter
{
    /// <summary>The kind of Asset this importer handles, such as <c>texture</c>. It selects the runtime loader too.</summary>
    string Kind { get; }

    /// <summary>The importer's version. Raising it changes the build id, so everything it produced is rebuilt.</summary>
    int Version { get; }

    /// <summary>Imports one Asset.</summary>
    byte[] Import(ImportContext context);
}

/// <summary>What an <see cref="IAssetImporter"/> is given to import one Asset.</summary>
public sealed class ImportContext
{
    internal ImportContext(string path, string? fragment, byte[] source, string targetProfile, TextureCompression textureCompression)
    {
        Path = path;
        Fragment = fragment;
        Source = source;
        TargetProfile = targetProfile;
        TextureCompression = textureCompression;
    }

    /// <summary>The normalised path of the Asset's source, relative to the content folder.</summary>
    public string Path { get; }

    /// <summary>The Sub-asset the Asset names within its source file, or null for the file's default Asset.</summary>
    public string? Fragment { get; }

    /// <summary>The source file's bytes.</summary>
    public byte[] Source { get; }

    /// <summary>The Target Profile being baked, so an importer can choose a per-platform format such as a texture compression.</summary>
    public string TargetProfile { get; }

    /// <summary>The block format the Target Profile bakes textures into: the one an importer of textures writes, never a second.</summary>
    public TextureCompression TextureCompression { get; }
}

/// <summary>One Asset to bake: where it came from, which importer handles it and what it needs.</summary>
public sealed class ContentSource
{
    /// <summary>Describes an Asset.</summary>
    /// <param name="path">The source path, relative to the content folder; it is normalised before use.</param>
    /// <param name="source">The source file's bytes.</param>
    /// <param name="kind">The kind of Asset, selecting the importer.</param>
    /// <param name="dataDependencies">Assets that must be loaded before this one can be decoded (a material needs its textures). Paths, optionally <c>path#fragment</c>.</param>
    /// <param name="referenceDependencies">Assets this one only refers to: they are part of any Asset Set that holds it, but loading it does not wait for them.</param>
    /// <param name="fragment">The Sub-asset this entry names within <paramref name="path"/>, or null for the default Asset.</param>
    public ContentSource(string path, byte[] source, string kind, IReadOnlyList<string>? dataDependencies = null, IReadOnlyList<string>? referenceDependencies = null, string? fragment = null)
    {
        Path = path ?? throw new ArgumentNullException(nameof(path));
        Source = source ?? throw new ArgumentNullException(nameof(source));
        Kind = kind ?? throw new ArgumentNullException(nameof(kind));
        DataDependencies = dataDependencies ?? Array.Empty<string>();
        ReferenceDependencies = referenceDependencies ?? Array.Empty<string>();
        Fragment = fragment;
    }

    /// <summary>The source path as given.</summary>
    public string Path { get; }

    /// <summary>The source file's bytes.</summary>
    public byte[] Source { get; }

    /// <summary>The kind of Asset.</summary>
    public string Kind { get; }

    /// <summary>The Assets loading this one waits for.</summary>
    public IReadOnlyList<string> DataDependencies { get; }

    /// <summary>The Assets this one refers to without waiting for them.</summary>
    public IReadOnlyList<string> ReferenceDependencies { get; }

    /// <summary>The Sub-asset name, or null.</summary>
    public string? Fragment { get; }
}

/// <summary>
/// An Asset Set declaration: a name and a list, one entry per line, of Asset paths, folders (a path ending in <c>/</c> names every Asset beneath it) and
/// <c>//</c> comments. The Set holds those Assets and everything they depend on or refer to.
/// </summary>
public sealed class AssetSetSource
{
    /// <summary>Declares a Set.</summary>
    public AssetSetSource(string name, string text)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Text = text ?? throw new ArgumentNullException(nameof(text));
    }

    /// <summary>The Set's name. Its Asset Id is derived from it like a path's.</summary>
    public string Name { get; }

    /// <summary>The Set's entries.</summary>
    public string Text { get; }
}

/// <summary>Everything one bake of one Target Profile reads.</summary>
public sealed class BakeRequest
{
    /// <summary>The Target Profile to bake for, such as <c>win-x64</c> or <c>browser-wasm</c>.</summary>
    public string TargetProfile { get; set; } = string.Empty;

    /// <summary>The Launcher's <c>TextureCompression</c> for this profile (ADR 0023): the one block format its textures are baked into. <see cref="TextureCompression.BC"/> by default.</summary>
    public TextureCompression TextureCompression { get; set; } = TextureCompression.BC;

    /// <summary>The Engine Version, which is part of the build id because the byte formats belong to it.</summary>
    public string EngineVersion { get; set; } = string.Empty;

    /// <summary>The Set laid out in the first pack (the boot pack), so the game can start from one small read; null for none.</summary>
    public string? BootSet { get; set; }

    /// <summary>The size above which a pack is split. A single Asset larger than this gets a pack to itself.</summary>
    public long MaxPackBytes { get; set; } = 64L * 1024 * 1024;

    /// <summary>The Assets.</summary>
    public List<ContentSource> Sources { get; } = new List<ContentSource>();

    /// <summary>The Asset Sets.</summary>
    public List<AssetSetSource> Sets { get; } = new List<AssetSetSource>();

    /// <summary>The importers, one per kind.</summary>
    public List<IAssetImporter> Importers { get; } = new List<IAssetImporter>();
}

/// <summary>A problem the bake found, with a stable id.</summary>
public sealed class BakeDiagnostic
{
    internal BakeDiagnostic(string id, string message)
    {
        Id = id;
        Message = message;
    }

    /// <summary>The diagnostic id, <c>DNGEBKnnn</c>.</summary>
    public string Id { get; }

    /// <summary>What is wrong and what to change.</summary>
    public string Message { get; }

    /// <inheritdoc />
    public override string ToString() => Id + ": " + Message;
}

/// <summary>Raised when the bake finds a problem; it carries every problem found, not only the first.</summary>
public sealed class BakeException : Exception
{
    internal BakeException(IReadOnlyList<BakeDiagnostic> diagnostics)
        : base(Describe(diagnostics))
    {
        Diagnostics = diagnostics;
    }

    /// <summary>The problems, in a stable order.</summary>
    public IReadOnlyList<BakeDiagnostic> Diagnostics { get; }

    private static string Describe(IReadOnlyList<BakeDiagnostic> diagnostics)
    {
        var lines = new string[diagnostics.Count];
        for (var i = 0; i < lines.Length; i++)
        {
            lines[i] = diagnostics[i].ToString();
        }

        return string.Join(Environment.NewLine, lines);
    }
}

/// <summary>The files one bake produced: the manifest and the Content Packs, by the path-free names a Content Area serves them under.</summary>
public sealed class BakeResult
{
    internal BakeResult(
        ulong buildId,
        string manifestName,
        IReadOnlyDictionary<string, byte[]> files,
        IReadOnlyList<string> packNames,
        IReadOnlyList<IReadOnlyList<string>> packContents,
        IReadOnlyDictionary<string, IReadOnlyList<string>> setMembers)
    {
        BuildId = buildId;
        ManifestName = manifestName;
        Files = files;
        PackNames = packNames;
        PackContents = packContents;
        SetMembers = setMembers;
    }

    /// <summary>The build id every pack and the manifest carry. It does not depend on the Target Profile.</summary>
    public ulong BuildId { get; }

    /// <summary>The name of the manifest file in <see cref="Files"/>.</summary>
    public string ManifestName { get; }

    /// <summary>Every output file by name: the manifest and each pack.</summary>
    public IReadOnlyDictionary<string, byte[]> Files { get; }

    /// <summary>The pack names in pack order; the first is the boot pack when a boot Set was given.</summary>
    public IReadOnlyList<string> PackNames { get; }

    /// <summary>The Asset paths each pack holds, parallel to <see cref="PackNames"/>.</summary>
    public IReadOnlyList<IReadOnlyList<string>> PackContents { get; }

    /// <summary>The Asset paths each Set holds, dependencies included, by Set name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> SetMembers { get; }

    /// <summary>Writes every output file into <paramref name="directory"/>, creating it.</summary>
    public void WriteTo(string directory)
    {
        if (directory is null)
        {
            throw new ArgumentNullException(nameof(directory));
        }

        Directory.CreateDirectory(directory);
        foreach (var file in Files)
        {
            File.WriteAllBytes(System.IO.Path.Combine(directory, file.Key), file.Value);
        }
    }
}
