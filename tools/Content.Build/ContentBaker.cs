using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using DotNetGE.Assets;

namespace DotNetGE.Content.Build;

/// <summary>
/// Bakes Assets into the Content Packs and manifest of one Target Profile (ADR 0017). The result is a pure function of the request: the same inputs, in any
/// order, give byte-identical files. Problems are collected as <see cref="BakeDiagnostic"/>s with ids <c>DNGEBK001</c> to <c>DNGEBK009</c> and raised together.
/// </summary>
public static class ContentBaker
{
    private sealed class Asset
    {
        public Asset(ContentSource source, string key, string path, string? fragment)
        {
            Source = source;
            Key = key;
            Path = path;
            Fragment = fragment;
            Id = AssetIdentity.Hash(path, fragment);
        }

        public ContentSource Source { get; }

        public string Key { get; }

        public string Path { get; }

        public string? Fragment { get; }

        public ulong Id { get; }

        public List<Asset> DataDependencies { get; } = new List<Asset>();

        public List<Asset> ReferenceDependencies { get; } = new List<Asset>();

        public byte[] Baked { get; set; } = Array.Empty<byte>();
    }

    private sealed class SetPlan
    {
        public SetPlan(string name, ulong id)
        {
            Name = name;
            Id = id;
        }

        public string Name { get; }

        public ulong Id { get; }

        public List<string> Entries { get; } = new List<string>();

        public List<Asset> Roots { get; } = new List<Asset>();

        public List<Asset> Closure { get; set; } = new List<Asset>();
    }

    /// <summary>Bakes <paramref name="request"/>.</summary>
    /// <exception cref="BakeException">The inputs have a problem; the exception lists every one found.</exception>
    public static BakeResult Bake(BakeRequest request)
    {
        if (request is null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        var diagnostics = new List<BakeDiagnostic>();
        CheckTextureCompression(request, diagnostics);
        var importers = IndexImporters(request, diagnostics);
        var assets = IndexAssets(request, diagnostics);

        foreach (var asset in assets)
        {
            if (!importers.ContainsKey(asset.Source.Kind))
            {
                diagnostics.Add(new BakeDiagnostic("DNGEBK003", "'" + asset.Key + "' has kind '" + asset.Source.Kind + "' and no importer for that kind was given."));
            }
        }

        var byKey = new Dictionary<string, Asset>(StringComparer.Ordinal);
        foreach (var asset in assets)
        {
            byKey[asset.Key] = asset;
        }

        ResolveDependencies(assets, byKey, diagnostics);
        FindDataCycles(assets, diagnostics);
        var sets = PlanSets(request, assets, byKey, diagnostics);
        Throw(diagnostics);

        foreach (var asset in assets)
        {
            try
            {
                var baked = importers[asset.Source.Kind].Import(new ImportContext(asset.Path, asset.Fragment, asset.Source.Source, request.TargetProfile, request.TextureCompression));
                if (baked is null)
                {
                    diagnostics.Add(new BakeDiagnostic("DNGEBK008", "The '" + asset.Source.Kind + "' importer returned no bytes for '" + asset.Key + "'."));
                }
                else
                {
                    asset.Baked = baked;
                }
            }
            catch (Exception exception)
            {
                diagnostics.Add(new BakeDiagnostic("DNGEBK008", "The '" + asset.Source.Kind + "' importer failed on '" + asset.Key + "': " + exception.Message));
            }
        }

        Throw(diagnostics);

        var buildId = ComputeBuildId(request, importers, assets, sets);
        return Layout(request, buildId, assets, sets);
    }

    /// <summary>
    /// A Target Profile bakes its textures into one block format (ADR 0023, ADR 0033). A format the baker has no encoder for fails the bake whether or not the
    /// content holds a texture, so a profile cannot quietly ship uncompressed or wrongly compressed textures.
    /// </summary>
    private static void CheckTextureCompression(BakeRequest request, List<BakeDiagnostic> diagnostics)
    {
        var compression = request.TextureCompression;
        if (!compression.IsKnown)
        {
            diagnostics.Add(new BakeDiagnostic("DNGEBK012", "Target Profile '" + request.TargetProfile + "' selects TextureCompression '" + compression.Name + "', which is not one of BC, ASTC, ETC2 or None."));
        }
        else if (!compression.HasEncoder)
        {
            diagnostics.Add(new BakeDiagnostic("DNGEBK011", "Target Profile '" + request.TargetProfile + "' selects TextureCompression " + compression.Name + ", which has no encoder yet; only BC and None can be baked. Choose BC or None for this profile."));
        }
    }

    private static Dictionary<string, IAssetImporter> IndexImporters(BakeRequest request, List<BakeDiagnostic> diagnostics)
    {
        var importers = new Dictionary<string, IAssetImporter>(StringComparer.Ordinal);
        foreach (var importer in request.Importers)
        {
            if (importers.ContainsKey(importer.Kind))
            {
                diagnostics.Add(new BakeDiagnostic("DNGEBK009", "More than one importer was given for kind '" + importer.Kind + "'."));
            }
            else
            {
                importers.Add(importer.Kind, importer);
            }
        }

        return importers;
    }

    private static List<Asset> IndexAssets(BakeRequest request, List<BakeDiagnostic> diagnostics)
    {
        var ordered = new List<ContentSource>(request.Sources);
        ordered.Sort((a, b) => string.CompareOrdinal(a.Path + "#" + a.Fragment, b.Path + "#" + b.Fragment));

        var assets = new List<Asset>();
        var byKey = new Dictionary<string, Asset>(StringComparer.Ordinal);
        var byFoldedKey = new Dictionary<string, Asset>(StringComparer.OrdinalIgnoreCase);
        var byId = new Dictionary<ulong, Asset>();
        foreach (var source in ordered)
        {
            var path = AssetIdentity.Normalize(source.Path);
            var fragment = source.Fragment is null ? null : AssetIdentity.Normalize(source.Fragment);
            var key = fragment is null ? path : path + AssetIdentity.FragmentSeparator + fragment;

            var invalid = AssetIdentity.Validate(path);
            if (invalid is not null)
            {
                diagnostics.Add(new BakeDiagnostic("DNGEBK002", "The path '" + source.Path + "' is not valid on every V1 platform: " + invalid + "."));
                continue;
            }

            if (byKey.ContainsKey(key))
            {
                diagnostics.Add(new BakeDiagnostic("DNGEBK009", "'" + key + "' is given more than once."));
                continue;
            }

            if (byFoldedKey.TryGetValue(key, out var folded))
            {
                diagnostics.Add(new BakeDiagnostic("DNGEBK001", "'" + folded.Key + "' and '" + key + "' differ only by case, so they would be one file on a case-insensitive platform. Rename one."));
                continue;
            }

            var asset = new Asset(source, key, path, fragment);
            if (byId.TryGetValue(asset.Id, out var clash))
            {
                diagnostics.Add(new BakeDiagnostic("DNGEBK006", "'" + clash.Key + "' and '" + key + "' hash to the same Asset Id 0x" + asset.Id.ToString("x16") + ". Rename one."));
                continue;
            }

            byKey.Add(key, asset);
            byFoldedKey.Add(key, asset);
            byId.Add(asset.Id, asset);
            assets.Add(asset);
        }

        return assets;
    }

    private static string KeyOf(string text)
    {
        var hash = text.IndexOf(AssetIdentity.FragmentSeparator);
        if (hash < 0)
        {
            return AssetIdentity.Normalize(text);
        }

        return AssetIdentity.Normalize(text.Substring(0, hash)) + AssetIdentity.FragmentSeparator + AssetIdentity.Normalize(text.Substring(hash + 1));
    }

    private static void ResolveDependencies(List<Asset> assets, Dictionary<string, Asset> byKey, List<BakeDiagnostic> diagnostics)
    {
        foreach (var asset in assets)
        {
            Resolve(asset, asset.Source.DataDependencies, asset.DataDependencies, byKey, diagnostics);
            Resolve(asset, asset.Source.ReferenceDependencies, asset.ReferenceDependencies, byKey, diagnostics);
        }
    }

    private static void Resolve(Asset owner, IReadOnlyList<string> names, List<Asset> into, Dictionary<string, Asset> byKey, List<BakeDiagnostic> diagnostics)
    {
        var keys = new List<string>();
        foreach (var name in names)
        {
            var key = KeyOf(name);
            if (!keys.Contains(key))
            {
                keys.Add(key);
            }
        }

        keys.Sort(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            if (byKey.TryGetValue(key, out var dependency))
            {
                into.Add(dependency);
            }
            else
            {
                diagnostics.Add(new BakeDiagnostic("DNGEBK004", "'" + owner.Key + "' depends on '" + key + "', which is not among the Assets."));
            }
        }
    }

    /// <summary>Data dependencies are loaded first, so a loop of them could never load; references may loop freely.</summary>
    private static void FindDataCycles(List<Asset> assets, List<BakeDiagnostic> diagnostics)
    {
        var done = new HashSet<Asset>();
        var path = new List<Asset>();
        foreach (var asset in assets)
        {
            Visit(asset, path, done, diagnostics);
        }
    }

    private static void Visit(Asset asset, List<Asset> path, HashSet<Asset> done, List<BakeDiagnostic> diagnostics)
    {
        var at = path.IndexOf(asset);
        if (at >= 0)
        {
            var loop = new List<string>();
            for (var i = at; i < path.Count; i++)
            {
                loop.Add(path[i].Key);
            }

            loop.Add(asset.Key);
            diagnostics.Add(new BakeDiagnostic("DNGEBK010", "These Assets need each other's data and could never load: " + string.Join(" -> ", loop) + "."));
            return;
        }

        if (!done.Add(asset))
        {
            return;
        }

        path.Add(asset);
        foreach (var dependency in asset.DataDependencies)
        {
            Visit(dependency, path, done, diagnostics);
        }

        path.RemoveAt(path.Count - 1);
    }

    private static List<SetPlan> PlanSets(BakeRequest request, List<Asset> assets, Dictionary<string, Asset> byKey, List<BakeDiagnostic> diagnostics)
    {
        var ordered = new List<AssetSetSource>(request.Sets);
        ordered.Sort((a, b) => string.CompareOrdinal(AssetIdentity.Normalize(a.Name), AssetIdentity.Normalize(b.Name)));

        var plans = new List<SetPlan>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in ordered)
        {
            var name = AssetIdentity.Normalize(source.Name);
            if (!names.Add(name))
            {
                diagnostics.Add(new BakeDiagnostic("DNGEBK009", "The Asset Set '" + name + "' is declared more than once."));
                continue;
            }

            var plan = new SetPlan(name, AssetIdentity.Hash(name));
            var roots = new HashSet<Asset>();
            foreach (var raw in source.Text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                var entry = KeyOf(line);
                plan.Entries.Add(entry);
                var matched = false;
                if (entry.EndsWith("/", StringComparison.Ordinal))
                {
                    foreach (var asset in assets)
                    {
                        if (asset.Key.StartsWith(entry, StringComparison.Ordinal) && roots.Add(asset))
                        {
                            plan.Roots.Add(asset);
                        }

                        matched |= asset.Key.StartsWith(entry, StringComparison.Ordinal);
                    }
                }
                else if (byKey.TryGetValue(entry, out var asset))
                {
                    matched = true;
                    if (roots.Add(asset))
                    {
                        plan.Roots.Add(asset);
                    }
                }

                if (!matched)
                {
                    diagnostics.Add(new BakeDiagnostic("DNGEBK005", "The Asset Set '" + name + "' names '" + entry + "', which matches no Asset."));
                }
            }

            plan.Closure = ClosureOf(plan.Roots);
            plans.Add(plan);
        }

        if (request.BootSet is not null)
        {
            var boot = AssetIdentity.Normalize(request.BootSet);
            if (!names.Contains(boot))
            {
                diagnostics.Add(new BakeDiagnostic("DNGEBK007", "The boot Set '" + boot + "' is not among the declared Asset Sets."));
            }
        }

        return plans;
    }

    private static List<Asset> ClosureOf(List<Asset> roots)
    {
        var seen = new HashSet<Asset>();
        var stack = new Stack<Asset>(roots);
        while (stack.Count > 0)
        {
            var asset = stack.Pop();
            if (!seen.Add(asset))
            {
                continue;
            }

            foreach (var dependency in asset.DataDependencies)
            {
                stack.Push(dependency);
            }

            foreach (var dependency in asset.ReferenceDependencies)
            {
                stack.Push(dependency);
            }
        }

        var closure = new List<Asset>(seen);
        closure.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        return closure;
    }

    private static void Throw(List<BakeDiagnostic> diagnostics)
    {
        if (diagnostics.Count > 0)
        {
            throw new BakeException(diagnostics.ToArray());
        }
    }

    private static ulong ComputeBuildId(BakeRequest request, Dictionary<string, IAssetImporter> importers, List<Asset> assets, List<SetPlan> sets)
    {
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream, Encoding.UTF8))
        {
            // Everything that decides the bytes except the Target Profile, so one build has one id on every profile.
            writer.Write(request.EngineVersion);
            writer.Write(request.MaxPackBytes);
            writer.Write(request.BootSet is null ? string.Empty : AssetIdentity.Normalize(request.BootSet));

            var kinds = new List<string>(importers.Keys);
            kinds.Sort(StringComparer.Ordinal);
            foreach (var kind in kinds)
            {
                writer.Write(kind);
                writer.Write(importers[kind].Version);
            }

            using (var sha = SHA256.Create())
            {
                foreach (var asset in assets)
                {
                    writer.Write(asset.Key);
                    writer.Write(asset.Source.Kind);
                    writer.Write(sha.ComputeHash(asset.Source.Source));
                    foreach (var dependency in asset.DataDependencies)
                    {
                        writer.Write("d" + dependency.Key);
                    }

                    foreach (var dependency in asset.ReferenceDependencies)
                    {
                        writer.Write("r" + dependency.Key);
                    }
                }
            }

            foreach (var set in sets)
            {
                writer.Write(set.Name);
                foreach (var member in set.Closure)
                {
                    writer.Write(member.Key);
                }
            }

            writer.Flush();
            using (var sha = SHA256.Create())
            {
                var digest = sha.ComputeHash(stream.ToArray());
                ulong id = 0;
                for (var i = 0; i < 8; i++)
                {
                    id |= (ulong)digest[i] << (8 * i);
                }

                return id;
            }
        }
    }

    private static BakeResult Layout(BakeRequest request, ulong buildId, List<Asset> assets, List<SetPlan> sets)
    {
        var bootName = request.BootSet is null ? null : AssetIdentity.Normalize(request.BootSet);
        var order = new List<SetPlan>();
        foreach (var set in sets)
        {
            if (set.Name == bootName)
            {
                order.Insert(0, set);
            }
            else
            {
                order.Add(set);
            }
        }

        var placed = new HashSet<Asset>();
        var packs = new List<List<Asset>>();
        foreach (var set in order)
        {
            AddPacks(packs, set.Closure, placed, request.MaxPackBytes);
        }

        AddPacks(packs, assets, placed, request.MaxPackBytes);

        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var packNames = new List<string>();
        var packContents = new List<IReadOnlyList<string>>();
        var manifest = new ContentPackFormat.Manifest { BuildId = buildId, Profile = request.TargetProfile, EngineVersion = request.EngineVersion };
        for (var number = 0; number < packs.Count; number++)
        {
            var items = new List<ContentPackFormat.Item>();
            var paths = new List<string>();
            foreach (var asset in packs[number])
            {
                var dependencies = new List<ulong>();
                foreach (var dependency in asset.DataDependencies)
                {
                    dependencies.Add(dependency.Id);
                }

                items.Add(new ContentPackFormat.Item(asset.Id, asset.Source.Kind, asset.Baked, dependencies));
                paths.Add(asset.Key);
            }

            var bytes = ContentPackFormat.WritePack(buildId, number, items);
            var name = "content-" + number.ToString("D3", System.Globalization.CultureInfo.InvariantCulture) + ".pack";
            files.Add(name, bytes);
            packNames.Add(name);
            packContents.Add(paths);
            manifest.Packs.Add(new ContentPackFormat.ManifestPack(name, ContentPackFormat.HeadAndIndexLength(bytes)));
        }

        var setMembers = new SortedDictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var set in sets)
        {
            var ids = new List<ulong>();
            var keys = new List<string>();
            foreach (var member in set.Closure)
            {
                ids.Add(member.Id);
                keys.Add(member.Key);
            }

            manifest.Sets.Add(new ContentPackFormat.ManifestSet(set.Id, set.Name, ids));
            setMembers.Add(set.Name, keys);
        }

        files.Add(ContentPackFormat.DefaultManifestName, ContentPackFormat.WriteManifest(manifest));
        return new BakeResult(buildId, ContentPackFormat.DefaultManifestName, files, packNames, packContents, setMembers);
    }

    /// <summary>Places the not yet placed Assets of one group into packs of their own, starting a new pack when the next Asset would pass the limit.</summary>
    private static void AddPacks(List<List<Asset>> packs, List<Asset> group, HashSet<Asset> placed, long maxPackBytes)
    {
        List<Asset>? current = null;
        long size = 0;
        foreach (var asset in group)
        {
            if (!placed.Add(asset))
            {
                continue;
            }

            if (current is null || (current.Count > 0 && size + asset.Baked.Length > maxPackBytes))
            {
                current = new List<Asset>();
                packs.Add(current);
                size = 0;
            }

            current.Add(asset);
            size += asset.Baked.Length;
        }
    }
}
