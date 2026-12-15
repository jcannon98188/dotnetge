using System;
using System.Collections.Generic;

namespace DotNetGE.Assets;

/// <summary>
/// Builds one Content Pack in memory from Assets that are already in their baked form, with no bake step (ADR 0017: the virtual Content Area, where
/// tests register Assets under chosen ids). The build tool writes the same bytes through its own baker; this is the SPI for anything else that has to
/// make packs, such as a Platform Layer's virtual content.
/// </summary>
[UnstableApi]
public sealed class ContentPackBuilder
{
    private readonly ulong _buildId;
    private readonly int _packNumber;
    private readonly List<ContentPackFormat.Item> _items = [];
    private readonly HashSet<AssetId> _ids = [];

    /// <summary>Starts a pack that carries <paramref name="buildId"/> and is number <paramref name="packNumber"/> of its manifest.</summary>
    public ContentPackBuilder(ulong buildId, int packNumber)
    {
        _buildId = buildId;
        _packNumber = packNumber;
    }

    /// <summary>Adds an Asset: its id, the kind that selects its loader, its baked bytes and the Assets it depends on.</summary>
    /// <exception cref="ArgumentException">The id is already in the pack.</exception>
    public void Add(AssetId id, string kind, byte[] data, IReadOnlyList<AssetId>? dependencies = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(kind);
        ArgumentNullException.ThrowIfNull(data);
        if (!_ids.Add(id))
        {
            throw new ArgumentException($"Asset {id} is already in the pack.", nameof(id));
        }

        var deps = new ulong[dependencies?.Count ?? 0];
        for (var i = 0; i < deps.Length; i++)
        {
            deps[i] = dependencies![i].Value;
        }

        _items.Add(new ContentPackFormat.Item(id.Value, kind, data, deps));
    }

    /// <summary>The pack's bytes. The same Assets always give the same bytes, whatever order they were added in.</summary>
    public byte[] Build() => ContentPackFormat.WritePack(_buildId, _packNumber, _items);
}

/// <summary>Builds the manifest of a Target Profile's packs and Asset Sets in memory (see <see cref="ContentPackBuilder"/>).</summary>
[UnstableApi]
public sealed class ContentManifestBuilder
{
    private readonly ContentPackFormat.Manifest _manifest = new();

    /// <summary>Starts a manifest for <paramref name="profile"/> whose packs carry <paramref name="buildId"/>.</summary>
    public ContentManifestBuilder(ulong buildId, string profile, string engineVersion)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(engineVersion);
        _manifest.BuildId = buildId;
        _manifest.Profile = profile;
        _manifest.EngineVersion = engineVersion;
    }

    /// <summary>Lists a pack under <paramref name="name"/>, the path-free name its Content Area serves it by.</summary>
    public void AddPack(string name, byte[] packBytes)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(packBytes);
        _manifest.Packs.Add(new ContentPackFormat.ManifestPack(name, ContentPackFormat.HeadAndIndexLength(packBytes)));
    }

    /// <summary>Declares an Asset Set: the Assets, with their dependency closure already added, that loading the Set holds.</summary>
    public void AddSet(AssetSetRef set, string name, IReadOnlyList<AssetId> members)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(members);
        var ids = new ulong[members.Count];
        for (var i = 0; i < ids.Length; i++)
        {
            ids[i] = members[i].Value;
        }

        _manifest.Sets.Add(new ContentPackFormat.ManifestSet(set.Id.Value, name, ids));
    }

    /// <summary>The manifest's bytes.</summary>
    public byte[] Build() => ContentPackFormat.WriteManifest(_manifest);
}
