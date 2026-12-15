using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using DotNetGE.Assets;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace DotNetGE.Core.Generators;

/// <summary>
/// Generates the typed Asset catalog (ADR 0017, ADR 0023): one <c>AssetRef&lt;T&gt;</c> constant per Asset of the content folder and one <c>AssetSetRef</c> per
/// Asset Set file, so game code names an Asset through a value the compiler checks, and a rename or a deletion is a build error rather than a runtime miss.
/// </summary>
/// <remarks>
/// The inputs are AdditionalFiles: every file of the content folder (the MSBuild property <c>DotNetGEContentRoot</c> names the folder; paths are taken relative to
/// it) and one or more <c>.assetmap</c> files that say which runtime type each file extension loads as. The ids are the ones the baker packs and the runtime
/// computes, because all three compile the same <c>AssetIdentity</c> source.
/// </remarks>
[Generator(LanguageNames.CSharp)]
public sealed class AssetCatalogGenerator : IIncrementalGenerator
{
    private const string Category = "DotNetGE.Assets";
    private const string MapExtension = ".assetmap";
    private const string SetExtension = ".set";

    private static readonly DiagnosticDescriptor InvalidPath = new(
        "DNGEAS001",
        "Invalid Asset path",
        "The content file '{0}' cannot be an Asset: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor CaseCollision = new(
        "DNGEAS002",
        "Asset paths differ only in case",
        "The content files '{0}' and '{1}' differ only in case, so one of them breaks on a case-insensitive platform; rename one",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NameCollision = new(
        "DNGEAS003",
        "Asset names collide",
        "The content files '{0}' and '{1}' would both be called '{2}' in the catalog; rename one",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor BadMapLine = new(
        "DNGEAS004",
        "Invalid Asset map line",
        "'{0}' line {1}: {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var files = context.AdditionalTextsProvider
            .Select(static (text, token) => ContentItem.Of(text, token))
            .Collect();
        var config = context.AnalyzerConfigOptionsProvider
            .Select(static (options, _) => Config.Of(options));
        var assemblyName = context.CompilationProvider.Select(static (compilation, _) => compilation.AssemblyName ?? "Game");

        context.RegisterSourceOutput(
            files.Combine(config).Combine(assemblyName),
            static (production, input) => Emit(production, input.Left.Left, input.Left.Right, input.Right));
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<ContentItem> items, Config config, string assemblyName)
    {
        var map = ReadMap(context, items);
        var assets = new List<Entry>();
        var sets = new List<Entry>();
        foreach (var item in items)
        {
            if (item.IsMap)
            {
                continue;
            }

            if (!TryRelativePath(item.Path, config.ContentRoot, out var relative))
            {
                continue;
            }

            var isSet = relative.EndsWith(SetExtension, StringComparison.OrdinalIgnoreCase);
            string? type = null;
            if (!isSet && !map.TryGetValue(Extension(relative), out type))
            {
                continue;
            }

            var path = AssetIdentity.Normalize(relative);
            var problem = AssetIdentity.Validate(path);
            if (problem is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(InvalidPath, Location.None, relative, problem));
                continue;
            }

            (isSet ? sets : assets).Add(new Entry(path, type, AssetIdentity.Hash(path)));
        }

        var all = assets.Concat(sets).OrderBy(e => e.Path, StringComparer.Ordinal).ToList();
        var dropped = new HashSet<Entry>();
        var firstOfFolded = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var entry in all)
        {
            var folded = entry.Path.ToUpperInvariant();
            if (firstOfFolded.TryGetValue(folded, out var first))
            {
                context.ReportDiagnostic(Diagnostic.Create(CaseCollision, Location.None, first.Path, entry.Path));
                dropped.Add(entry);
            }
            else
            {
                firstOfFolded.Add(folded, entry);
            }
        }

        var assetEntries = Distinct(context, assets.Where(e => !dropped.Contains(e)), "AssetCatalog");
        var setEntries = Distinct(context, sets.Where(e => !dropped.Contains(e)), "AssetSets");
        if (assetEntries.Count == 0 && setEntries.Count == 0)
        {
            return;
        }

        var text = new StringBuilder();
        text.Append("// <auto-generated>\n");
        text.Append("// Generated by DotNetGE.Core.Generators.AssetCatalogGenerator from the content folder. Do not edit.\n");
        text.Append("// </auto-generated>\n");
        text.Append("#nullable enable\n\n");
        text.Append("namespace ").Append(config.RootNamespace ?? Sanitize(assemblyName)).Append('\n');
        text.Append("{\n");
        if (assetEntries.Count > 0)
        {
            text.Append("    /// <summary>A typed reference to every Asset of the content folder; the type is what the Asset loads as, so a wrong type does not compile.</summary>\n");
            text.Append("    internal static class AssetCatalog\n    {\n");
            AppendMembers(text, assetEntries, e => "global::DotNetGE.Assets.AssetRef<" + QualifyType(e.Type!) + ">");
            text.Append("    }\n");
        }

        if (setEntries.Count > 0)
        {
            if (assetEntries.Count > 0)
            {
                text.Append('\n');
            }

            text.Append("    /// <summary>A reference to every Asset Set file of the content folder.</summary>\n");
            text.Append("    internal static class AssetSets\n    {\n");
            AppendMembers(text, setEntries, _ => "global::DotNetGE.Assets.AssetSetRef");
            text.Append("    }\n");
        }

        text.Append("}\n");
        context.AddSource("DotNetGE.AssetCatalog.g.cs", SourceText.From(text.ToString(), Encoding.UTF8));
    }

    private static void AppendMembers(StringBuilder text, List<Named> entries, Func<Entry, string> typeOf)
    {
        var first = true;
        foreach (var named in entries)
        {
            if (!first)
            {
                text.Append('\n');
            }

            first = false;
            var type = typeOf(named.Entry);
            text.Append("        /// <summary>The ").Append(named.Entry.Type is null ? "Asset Set file" : "Asset").Append(" at <c>").Append(EscapeXml(named.Entry.Path)).Append("</c>.</summary>\n");
            text.Append("        public static readonly ").Append(type).Append(' ').Append(named.Name).Append(" = new ").Append(type)
                .Append("(new global::DotNetGE.Assets.AssetId(0x").Append(named.Entry.Id.ToString("X16", CultureInfo.InvariantCulture)).Append("UL));\n");
        }
    }

    private static List<Named> Distinct(SourceProductionContext context, IEnumerable<Entry> entries, string container)
    {
        var result = new List<Named>();
        var byName = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var entry in entries.OrderBy(e => e.Path, StringComparer.Ordinal))
        {
            var name = Identify(entry.Path);
            if (name == container)
            {
                name += "_";
            }

            if (byName.TryGetValue(name, out var other))
            {
                context.ReportDiagnostic(Diagnostic.Create(NameCollision, Location.None, other.Path, entry.Path, name));
                continue;
            }

            byName.Add(name, entry);
            result.Add(new Named(name, entry));
        }

        return result;
    }

    private static Dictionary<string, string> ReadMap(SourceProductionContext context, ImmutableArray<ContentItem> items)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.Where(i => i.IsMap).OrderBy(i => i.Path, StringComparer.Ordinal))
        {
            var lines = (item.MapText ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            for (var index = 0; index < lines.Length; index++)
            {
                var line = lines[index];
                var comment = line.IndexOf("//", StringComparison.Ordinal);
                if (comment >= 0)
                {
                    line = line.Substring(0, comment);
                }

                line = line.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                var equals = line.IndexOf('=');
                if (equals < 0)
                {
                    Bad(context, item, index, "expected '.extension = Namespace.Type'");
                    continue;
                }

                var extension = line.Substring(0, equals).Trim();
                var type = line.Substring(equals + 1).Trim();
                if (extension.Length < 2 || extension[0] != '.' || extension.IndexOfAny(new[] { '/', '\\', ' ' }) >= 0)
                {
                    Bad(context, item, index, "the extension must start with '.', as in '.png'");
                    continue;
                }

                if (type.Length == 0)
                {
                    Bad(context, item, index, "the runtime type is missing");
                    continue;
                }

                if (map.ContainsKey(extension))
                {
                    Bad(context, item, index, "the extension '" + extension + "' is already mapped");
                    continue;
                }

                map.Add(extension, type);
            }
        }

        return map;
    }

    private static void Bad(SourceProductionContext context, ContentItem item, int zeroBasedLine, string message) =>
        context.ReportDiagnostic(Diagnostic.Create(BadMapLine, Location.None, item.Path, zeroBasedLine + 1, message));

    private static bool TryRelativePath(string path, string? root, out string relative)
    {
        var full = path.Replace('\\', '/');
        if (string.IsNullOrEmpty(root))
        {
            relative = full;
            return true;
        }

        var prefix = root!.Replace('\\', '/').TrimEnd('/') + "/";
        if (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            relative = full.Substring(prefix.Length);
            return true;
        }

        relative = string.Empty;
        return false;
    }

    private static string Extension(string path)
    {
        var slash = path.LastIndexOf('/');
        var dot = path.LastIndexOf('.');
        return dot > slash ? path.Substring(dot) : string.Empty;
    }

    /// <summary>The C# member name of a path: its extension dropped and each word of it capitalised, so <c>textures/ground-tile.png</c> is <c>TexturesGroundTile</c>.</summary>
    private static string Identify(string path)
    {
        var extension = Extension(path);
        var stem = path.Substring(0, path.Length - extension.Length);
        var name = new StringBuilder();
        var startOfWord = true;
        foreach (var c in stem)
        {
            if (!char.IsLetterOrDigit(c))
            {
                startOfWord = true;
                continue;
            }

            name.Append(startOfWord ? char.ToUpperInvariant(c) : c);
            startOfWord = false;
        }

        if (name.Length == 0)
        {
            return "_";
        }

        return char.IsDigit(name[0]) ? "_" + name : name.ToString();
    }

    private static string QualifyType(string type) => type.StartsWith("global::", StringComparison.Ordinal) ? type : "global::" + type;

    private static string EscapeXml(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string Sanitize(string assemblyName)
    {
        var result = new StringBuilder();
        foreach (var c in assemblyName)
        {
            result.Append(char.IsLetterOrDigit(c) || c == '.' || c == '_' ? c : '_');
        }

        return result.Length > 0 && char.IsDigit(result[0]) ? "_" + result : result.ToString();
    }

    private sealed class Entry
    {
        public Entry(string path, string? type, ulong id)
        {
            Path = path;
            Type = type;
            Id = id;
        }

        public string Path { get; }

        public string? Type { get; }

        public ulong Id { get; }
    }

    private sealed class Named
    {
        public Named(string name, Entry entry)
        {
            Name = name;
            Entry = entry;
        }

        public string Name { get; }

        public Entry Entry { get; }
    }

    /// <summary>What the generator keeps of an AdditionalFile: its path, and its text only when it is an Asset map. Value equality lets the pipeline skip work when nothing changed.</summary>
    private sealed class ContentItem : IEquatable<ContentItem>
    {
        private ContentItem(string path, string? mapText)
        {
            Path = path;
            MapText = mapText;
        }

        public string Path { get; }

        public string? MapText { get; }

        public bool IsMap => MapText is not null;

        public static ContentItem Of(AdditionalText text, System.Threading.CancellationToken token) =>
            text.Path.EndsWith(MapExtension, StringComparison.OrdinalIgnoreCase)
                ? new ContentItem(text.Path, text.GetText(token)?.ToString() ?? string.Empty)
                : new ContentItem(text.Path, null);

        public bool Equals(ContentItem? other) => other is not null && Path == other.Path && MapText == other.MapText;

        public override bool Equals(object? obj) => Equals(obj as ContentItem);

        public override int GetHashCode() => Path.GetHashCode();
    }

    private sealed class Config : IEquatable<Config>
    {
        private Config(string? contentRoot, string? rootNamespace)
        {
            ContentRoot = contentRoot;
            RootNamespace = rootNamespace;
        }

        public string? ContentRoot { get; }

        public string? RootNamespace { get; }

        public static Config Of(Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider options)
        {
            options.GlobalOptions.TryGetValue("build_property.DotNetGEContentRoot", out var root);
            options.GlobalOptions.TryGetValue("build_property.RootNamespace", out var ns);
            return new Config(string.IsNullOrWhiteSpace(root) ? null : root, string.IsNullOrWhiteSpace(ns) ? null : ns);
        }

        public bool Equals(Config? other) => other is not null && ContentRoot == other.ContentRoot && RootNamespace == other.RootNamespace;

        public override bool Equals(object? obj) => Equals(obj as Config);

        public override int GetHashCode() => (ContentRoot?.GetHashCode() ?? 0) ^ (RootNamespace?.GetHashCode() ?? 0);
    }
}
