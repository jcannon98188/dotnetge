using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Localisation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace DotNetGE.Core.Generators;

/// <summary>
/// Generates the typed String Table catalogue (ADR 0024): one <c>StringKey</c> member of <c>Strings.&lt;Table&gt;</c> for every key of the default locale, so
/// game code names a message through a value the compiler checks and a key that is not in the String Table is a compile error.
/// </summary>
/// <remarks>
/// The inputs are AdditionalFiles named <c>table.locale.strings</c> under the content folder (the MSBuild property <c>DotNetGEContentRoot</c>) and the
/// assembly attribute <c>[assembly: GameLocales("en", "fr", Default = "en")]</c>. The default locale defines the key set: a key that only another locale has is
/// an error (DNGELO001), a key a declared locale lacks is a warning (DNGELO002). The ids are the ones the baker packs and the runtime computes, because all
/// three compile the same <c>StringIdentity</c> source.
/// </remarks>
[Generator(LanguageNames.CSharp)]
public sealed class StringCatalogGenerator : IIncrementalGenerator
{
    private const string Category = "DotNetGE.Localisation";
    private const string AttributeName = "DotNetGE.Localisation.GameLocalesAttribute";
    private const string FallbackDefaultLocale = "en";

    private static readonly DiagnosticDescriptor ExtraKey = new(
        "DNGELO001",
        "Key only in a non-default locale",
        "The String Table '{0}' has the key '{1}' in the locale '{2}' but not in the default locale '{3}'; the default locale defines the key set, so add it there or remove it",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor MissingKey = new(
        "DNGELO002",
        "Key missing in a locale",
        "The String Table '{0}' has no key '{1}' in the locale '{2}'; the text falls back to the default locale '{3}'",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor BadLine = new(
        "DNGELO003",
        "Invalid String Table line",
        "'{0}' line {1}: {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NameCollision = new(
        "DNGELO004",
        "String names collide",
        "The keys '{0}' and '{1}' of the String Table '{2}' would both be called '{3}' in the catalogue; rename one",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UndeclaredLocale = new(
        "DNGELO005",
        "Locale not declared",
        "The file '{0}' is in the locale '{1}', which GameLocales does not list; add it to [assembly: GameLocales(...)] or remove the file",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor BadFileName = new(
        "DNGELO006",
        "Invalid String Table file name",
        "The file '{0}' is not a String Table: name it table.locale.strings, as in ui.en.strings",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NoDefaultFile = new(
        "DNGELO007",
        "String Table has no default locale file",
        "The String Table '{0}' has no file in the default locale '{1}', which defines its keys",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NoLocaleFile = new(
        "DNGELO008",
        "String Table has no file for a locale",
        "The String Table '{0}' has no file in the declared locale '{1}'; every text falls back to the default locale '{2}'",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor BadLocaleDeclaration = new(
        "DNGELO009",
        "Invalid GameLocales",
        "GameLocales: {0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var files = context.AdditionalTextsProvider
            .Where(static text => text.Path.EndsWith(StringIdentity.FileExtension, StringComparison.OrdinalIgnoreCase))
            .Select(static (text, token) => TableFile.Of(text, token))
            .Collect();
        var config = context.AnalyzerConfigOptionsProvider
            .Select(static (options, _) => Config.Of(options));
        var locales = context.CompilationProvider
            .Select(static (compilation, _) => LocaleDeclaration.Of(compilation));

        context.RegisterSourceOutput(
            files.Combine(config).Combine(locales),
            static (production, input) => Emit(production, input.Left.Left, input.Left.Right, input.Right));
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<TableFile> files, Config config, LocaleDeclaration declaration)
    {
        if (files.IsDefaultOrEmpty)
        {
            return;
        }

        if (declaration.Problem is not null)
        {
            context.ReportDiagnostic(Diagnostic.Create(BadLocaleDeclaration, Location.None, declaration.Problem));
        }

        // table -> locale -> entries
        var tables = new SortedDictionary<string, SortedDictionary<string, List<StringsEntry>>>(StringComparer.Ordinal);
        foreach (var file in files.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            if (!TryRelativePath(file.Path, config.ContentRoot, out var relative))
            {
                continue;
            }

            var path = AssetIdentity.Normalize(relative);
            if (!StringIdentity.TrySplitPath(path, out var table, out var locale) || AssetIdentity.Validate(path) is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(BadFileName, Location.None, relative));
                continue;
            }

            if (declaration.Locales.Count > 0 && !declaration.Locales.Contains(locale, StringComparer.OrdinalIgnoreCase))
            {
                context.ReportDiagnostic(Diagnostic.Create(UndeclaredLocale, Location.None, relative, locale));
                continue;
            }

            var problems = new List<KeyValuePair<int, string>>();
            var entries = StringsFile.Parse(file.Text, problems);
            foreach (var problem in problems)
            {
                context.ReportDiagnostic(Diagnostic.Create(BadLine, Location.None, relative, problem.Key, problem.Value));
            }

            if (!tables.TryGetValue(table, out var byLocale))
            {
                byLocale = new SortedDictionary<string, List<StringsEntry>>(StringComparer.OrdinalIgnoreCase);
                tables.Add(table, byLocale);
            }

            if (byLocale.ContainsKey(locale))
            {
                context.ReportDiagnostic(Diagnostic.Create(BadFileName, Location.None, relative + " (a second file for the same table and locale)"));
                continue;
            }

            byLocale.Add(locale, entries);
        }

        var defaultLocale = DefaultLocale(declaration, tables);
        var emitted = new List<(string Table, List<StringsEntry> Entries)>();
        foreach (var pair in tables)
        {
            var table = pair.Key;
            var byLocale = pair.Value;
            if (!byLocale.TryGetValue(defaultLocale, out var defaults))
            {
                context.ReportDiagnostic(Diagnostic.Create(NoDefaultFile, Location.None, table, defaultLocale));
                continue;
            }

            var defaultKeys = new HashSet<string>(defaults.Select(e => e.Key), StringComparer.Ordinal);
            foreach (var other in byLocale)
            {
                if (string.Equals(other.Key, defaultLocale, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var keys = new HashSet<string>(other.Value.Select(e => e.Key), StringComparer.Ordinal);
                foreach (var entry in other.Value.Where(e => !defaultKeys.Contains(e.Key)).OrderBy(e => e.Key, StringComparer.Ordinal))
                {
                    context.ReportDiagnostic(Diagnostic.Create(ExtraKey, Location.None, table, entry.Key, other.Key, defaultLocale));
                }

                foreach (var entry in defaults.Where(e => !keys.Contains(e.Key)).OrderBy(e => e.Key, StringComparer.Ordinal))
                {
                    context.ReportDiagnostic(Diagnostic.Create(MissingKey, Location.None, table, entry.Key, other.Key, defaultLocale));
                }
            }

            foreach (var locale in declaration.Locales)
            {
                if (!string.Equals(locale, defaultLocale, StringComparison.OrdinalIgnoreCase) && !byLocale.ContainsKey(locale))
                {
                    context.ReportDiagnostic(Diagnostic.Create(NoLocaleFile, Location.None, table, locale, defaultLocale));
                }
            }

            emitted.Add((table, defaults));
        }

        if (emitted.Count == 0)
        {
            return;
        }

        var text = new StringBuilder();
        text.Append("// <auto-generated>\n");
        text.Append("// Generated by DotNetGE.Core.Generators.StringCatalogGenerator from the String Tables of the content folder. Do not edit.\n");
        text.Append("// </auto-generated>\n");
        text.Append("#nullable enable\n\n");
        text.Append("namespace ").Append(config.RootNamespace ?? Sanitize(declaration.AssemblyName)).Append('\n');
        text.Append("{\n");
        text.Append("    /// <summary>A typed reference to every message of the default locale's String Tables, so a key that is not in the String Table does not compile.</summary>\n");
        text.Append("    internal static class Strings\n    {\n");
        var usedTables = new Dictionary<string, string>(StringComparer.Ordinal);
        var firstTable = true;
        foreach (var (table, entries) in emitted)
        {
            var tableName = Identify(table);
            if (tableName == "Strings")
            {
                tableName += "_";
            }

            if (usedTables.TryGetValue(tableName, out var otherTable))
            {
                context.ReportDiagnostic(Diagnostic.Create(NameCollision, Location.None, otherTable, table, "(tables)", tableName));
                continue;
            }

            usedTables.Add(tableName, table);
            if (!firstTable)
            {
                text.Append('\n');
            }

            firstTable = false;
            text.Append("        /// <summary>The messages of the String Table <c>").Append(EscapeXml(table)).Append("</c>.</summary>\n");
            text.Append("        public static class ").Append(tableName).Append("\n        {\n");
            var usedNames = new Dictionary<string, string>(StringComparer.Ordinal);
            var firstKey = true;
            foreach (var entry in entries.OrderBy(e => e.Key, StringComparer.Ordinal))
            {
                var name = Identify(entry.Key);
                if (name == tableName)
                {
                    name += "_";
                }

                if (usedNames.TryGetValue(name, out var otherKey))
                {
                    context.ReportDiagnostic(Diagnostic.Create(NameCollision, Location.None, otherKey, entry.Key, table, name));
                    continue;
                }

                usedNames.Add(name, entry.Key);
                if (!firstKey)
                {
                    text.Append('\n');
                }

                firstKey = false;
                text.Append("            /// <summary>The message <c>").Append(EscapeXml(entry.Key)).Append("</c>: <c>").Append(EscapeXml(Summary(entry.Message))).Append("</c></summary>\n");
                text.Append("            public static readonly global::DotNetGE.Localisation.StringKey ").Append(name)
                    .Append(" = new global::DotNetGE.Localisation.StringKey(\"").Append(EscapeString(table)).Append("\", \"").Append(EscapeString(entry.Key)).Append("\");\n");
            }

            text.Append("        }\n");
        }

        text.Append("    }\n");
        text.Append("}\n");
        context.AddSource("DotNetGE.Strings.g.cs", SourceText.From(text.ToString(), Encoding.UTF8));
    }

    private static string DefaultLocale(LocaleDeclaration declaration, SortedDictionary<string, SortedDictionary<string, List<StringsEntry>>> tables)
    {
        if (declaration.Default is not null)
        {
            return declaration.Default;
        }

        var present = new SortedSet<string>(tables.Values.SelectMany(t => t.Keys), StringComparer.OrdinalIgnoreCase);
        return present.Contains(FallbackDefaultLocale) ? FallbackDefaultLocale : present.FirstOrDefault() ?? FallbackDefaultLocale;
    }

    private static string Summary(string message)
    {
        var line = message.Replace("\n", " ");
        return line.Length <= 80 ? line : line.Substring(0, 77) + "...";
    }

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

    /// <summary>The C# member name of a table path or a dotted key: each word capitalised and the separators dropped, so <c>menu.start-game</c> is <c>MenuStartGame</c>.</summary>
    private static string Identify(string text)
    {
        var name = new StringBuilder();
        var startOfWord = true;
        foreach (var c in text)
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

    private static string EscapeXml(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string EscapeString(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string Sanitize(string assemblyName)
    {
        var result = new StringBuilder();
        foreach (var c in assemblyName)
        {
            result.Append(char.IsLetterOrDigit(c) || c == '.' || c == '_' ? c : '_');
        }

        return result.Length > 0 && char.IsDigit(result[0]) ? "_" + result : result.ToString();
    }

    /// <summary>What the generator keeps of a String Table file: its path and text. Value equality lets the pipeline skip work when nothing changed.</summary>
    private sealed class TableFile : IEquatable<TableFile>
    {
        private TableFile(string path, string text)
        {
            Path = path;
            Text = text;
        }

        public string Path { get; }

        public string Text { get; }

        public static TableFile Of(AdditionalText text, System.Threading.CancellationToken token) => new(text.Path, text.GetText(token)?.ToString() ?? string.Empty);

        public bool Equals(TableFile? other) => other is not null && Path == other.Path && Text == other.Text;

        public override bool Equals(object? obj) => Equals(obj as TableFile);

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

    /// <summary>The <c>GameLocales</c> assembly attribute, read from the compilation.</summary>
    private sealed class LocaleDeclaration : IEquatable<LocaleDeclaration>
    {
        private LocaleDeclaration(string assemblyName, IReadOnlyList<string> locales, string? defaultLocale, string? problem)
        {
            AssemblyName = assemblyName;
            Locales = locales;
            Default = defaultLocale;
            Problem = problem;
        }

        public string AssemblyName { get; }

        /// <summary>The declared locales; empty when the assembly has no attribute (every locale of the files is then accepted).</summary>
        public IReadOnlyList<string> Locales { get; }

        public string? Default { get; }

        public string? Problem { get; }

        public static LocaleDeclaration Of(Compilation compilation)
        {
            var assemblyName = compilation.AssemblyName ?? "Game";
            foreach (var attribute in compilation.Assembly.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() != AttributeName)
                {
                    continue;
                }

                var locales = new List<string>();
                if (attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Kind == TypedConstantKind.Array)
                {
                    foreach (var value in attribute.ConstructorArguments[0].Values)
                    {
                        if (value.Value is string tag)
                        {
                            locales.Add(tag);
                        }
                    }
                }

                string? defaultLocale = null;
                foreach (var named in attribute.NamedArguments)
                {
                    if (named.Key == "Default" && named.Value.Value is string d)
                    {
                        defaultLocale = d;
                    }
                }

                string? problem = null;
                foreach (var tag in locales)
                {
                    if (!StringIdentity.IsLocaleTag(tag))
                    {
                        problem = "'" + tag + "' is not a BCP 47 language tag";
                    }
                }

                if (locales.Count == 0)
                {
                    problem = "list at least one locale";
                }
                else if (defaultLocale is null)
                {
                    defaultLocale = locales[0];
                }
                else if (!locales.Contains(defaultLocale, StringComparer.OrdinalIgnoreCase))
                {
                    problem = "the default locale '" + defaultLocale + "' is not one of the listed locales";
                }

                return new LocaleDeclaration(assemblyName, locales, defaultLocale, problem);
            }

            return new LocaleDeclaration(assemblyName, new List<string>(), null, null);
        }

        public bool Equals(LocaleDeclaration? other) =>
            other is not null && AssemblyName == other.AssemblyName && Default == other.Default && Problem == other.Problem && Locales.SequenceEqual(other.Locales);

        public override bool Equals(object? obj) => Equals(obj as LocaleDeclaration);

        public override int GetHashCode() => AssemblyName.GetHashCode();
    }
}
