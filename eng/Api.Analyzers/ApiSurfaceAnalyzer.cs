using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DotNetGE.Api.Analyzers;

/// <summary>
/// The public-API check (ADR 0030). The externally visible API of an assembly must equal what
/// <c>PublicAPI.Shipped.txt</c> and <c>PublicAPI.Unshipped.txt</c> declare, so every API change is a reviewable diff of those files,
/// and a Stable API may not expose an Unstable type.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ApiSurfaceAnalyzer : DiagnosticAnalyzer
{
    public const string ShippedFile = "PublicAPI.Shipped.txt";
    public const string UnshippedFile = "PublicAPI.Unshipped.txt";

    private static readonly DiagnosticDescriptor Undeclared = new(
        "DNGE0301",
        "Public API is not declared",
        "Public API '{0}' is not declared. Add this line to PublicAPI.Unshipped.txt (and add a Change Fragment under changes/).",
        "DotNetGE.Api",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    private static readonly DiagnosticDescriptor Stale = new(
        "DNGE0302",
        "Declared public API does not exist",
        "'{0}' is declared in {1} but the assembly no longer exposes it. For a shipped line, add it to PublicAPI.Unshipped.txt prefixed with *REMOVED*; for an unshipped line, delete it.",
        "DotNetGE.Api",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    private static readonly DiagnosticDescriptor TierLeak = new(
        "DNGE0303",
        "Stable API exposes an Unstable type",
        "Stable API '{0}' exposes the Unstable type '{1}'. Mark '{0}' [UnstableApi] too, or keep '{1}' out of its signature.",
        "DotNetGE.Api",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Undeclared, Stale, TierLeak];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationAction(Analyze);
    }

    private static void Analyze(CompilationAnalysisContext context)
    {
        var entries = ApiSurface.Entries(context.Compilation).ToArray();
        var expected = new Dictionary<string, string>(StringComparer.Ordinal); // line -> file it came from
        var removed = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in context.Options.AdditionalFiles)
        {
            var name = System.IO.Path.GetFileName(file.Path);
            if (name is not (ShippedFile or UnshippedFile))
            {
                continue;
            }

            foreach (var raw in file.GetText(context.CancellationToken)?.ToString().Split('\n') ?? [])
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                if (line.StartsWith(ApiSurface.RemovedMarker, StringComparison.Ordinal))
                {
                    removed.Add(line.Substring(ApiSurface.RemovedMarker.Length));
                }
                else
                {
                    expected[line] = name;
                }
            }
        }

        foreach (var line in removed)
        {
            expected.Remove(line);
        }

        var actual = new HashSet<string>(entries.Select(e => e.Line), StringComparer.Ordinal);

        foreach (var entry in entries.Where(e => !expected.ContainsKey(e.Line)))
        {
            var location = entry.Symbol.Locations.FirstOrDefault(l => l.IsInSource) ?? Location.None;
            context.ReportDiagnostic(Diagnostic.Create(Undeclared, location, entry.Line));
        }

        foreach (var pair in expected.Where(p => !actual.Contains(p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            context.ReportDiagnostic(Diagnostic.Create(Stale, Location.None, pair.Key, pair.Value));
        }

        foreach (var symbol in entries.Where(e => !e.Unstable).Select(e => e.Symbol).Distinct(SymbolEqualityComparer.Default))
        {
            foreach (var leaked in ApiSurface.SignatureTypes(symbol!).Where(ApiSurface.IsUnstable).Distinct(SymbolEqualityComparer.Default))
            {
                var location = symbol!.Locations.FirstOrDefault(l => l.IsInSource) ?? Location.None;
                context.ReportDiagnostic(Diagnostic.Create(TierLeak, location, symbol.ToDisplayString(), leaked!.ToDisplayString()));
            }
        }
    }
}
