using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DotNetGE.Api.Analyzers;

/// <summary>One line of a package's public API, with the symbol it describes and its tier.</summary>
public sealed class ApiEntry(string line, ISymbol symbol, bool unstable)
{
    public string Line { get; } = line;

    public ISymbol Symbol { get; } = symbol;

    public bool Unstable { get; } = unstable;
}

/// <summary>
/// Describes the externally visible API of an assembly as sorted one-line entries (ADR 0030): the form of
/// <c>PublicAPI.Shipped.txt</c> and <c>PublicAPI.Unshipped.txt</c>. Unstable entries carry the <c>[unstable] </c> tag;
/// an API is Unstable when it, a containing type or its assembly is marked <c>[DotNetGE.UnstableApi]</c>.
/// </summary>
public static class ApiSurface
{
    public const string UnstableTag = "[unstable] ";
    public const string RemovedMarker = "*REMOVED*";
    private const string UnstableAttributeName = "DotNetGE.UnstableApiAttribute";

    private static readonly SymbolDisplayFormat TypeFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
            | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
            | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    private static readonly SymbolDisplayFormat MemberFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeExplicitInterface,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeModifiers,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
            | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
            | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    public static IEnumerable<string> Lines(Compilation compilation) => Entries(compilation).Select(e => e.Line).OrderBy(l => l, System.StringComparer.Ordinal);

    public static IEnumerable<ApiEntry> Entries(Compilation compilation)
    {
        foreach (var type in Types(compilation.Assembly.GlobalNamespace).Where(IsVisible))
        {
            foreach (var entry in TypeEntries(type))
            {
                yield return entry;
            }
        }
    }

    public static bool IsUnstable(ISymbol symbol)
    {
        for (var current = symbol; current is not null and not INamespaceSymbol; current = current.ContainingSymbol)
        {
            if (Marked(current))
            {
                return true;
            }
        }

        return symbol.ContainingAssembly is { } assembly && Marked(assembly);
    }

    private static bool Marked(ISymbol symbol) => symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == UnstableAttributeName);

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol ns)
    {
        foreach (var type in ns.GetTypeMembers())
        {
            yield return type;
            foreach (var nested in NestedTypes(type))
            {
                yield return nested;
            }
        }

        foreach (var child in ns.GetNamespaceMembers())
        {
            foreach (var type in Types(child))
            {
                yield return type;
            }
        }
    }

    private static IEnumerable<INamedTypeSymbol> NestedTypes(INamedTypeSymbol type)
    {
        foreach (var nested in type.GetTypeMembers())
        {
            yield return nested;
            foreach (var deeper in NestedTypes(nested))
            {
                yield return deeper;
            }
        }
    }

    /// <summary>Public, or protected in a type that can be derived from, all the way out to the namespace.</summary>
    private static bool IsVisible(ISymbol symbol)
    {
        for (var current = symbol; current is not null and not INamespaceSymbol; current = current.ContainingSymbol)
        {
            switch (current.DeclaredAccessibility)
            {
                case Accessibility.Public:
                    break;
                case Accessibility.Protected or Accessibility.ProtectedOrInternal when current.ContainingType is { IsSealed: false }:
                    break;
                default:
                    return false;
            }
        }

        return true;
    }

    private static IEnumerable<ApiEntry> TypeEntries(INamedTypeSymbol type)
    {
        // A member is Unstable when it, its type or its assembly is marked, so [UnstableApi] works on a single member of a Stable type
        // (an SPI entry point such as Game.Frame) as the attribute's documentation promises.
        ApiEntry Make(string line, ISymbol symbol)
        {
            var unstable = IsUnstable(symbol);
            return new((unstable ? UnstableTag : "") + line, symbol, unstable);
        }

        yield return Make(type.ToDisplayString(TypeFormat), type);

        if (type.TypeKind == TypeKind.Delegate)
        {
            if (type.DelegateInvokeMethod is { } invoke)
            {
                yield return Make(MethodLine(invoke), invoke);
            }

            yield break;
        }

        foreach (var member in type.GetMembers())
        {
            if ((member.Name.Length > 0 && member.Name[0] == '<') || !IsVisible(member))
            {
                continue;
            }

            switch (member)
            {
                case IMethodSymbol { MethodKind: MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove or MethodKind.EventRaise or MethodKind.Destructor or MethodKind.StaticConstructor }:
                    break;
                case IMethodSymbol method when type.TypeKind == TypeKind.Enum || method.IsImplicitlyDeclared && method.MethodKind != MethodKind.Constructor:
                    break;
                case IMethodSymbol method:
                    yield return Make(MethodLine(method), method);
                    break;
                case IPropertySymbol property:
                    var name = property.ToDisplayString(MemberFormat);
                    if (property.GetMethod is { } getter && IsVisible(getter))
                    {
                        yield return Make($"{name}.get -> {property.Type.ToDisplayString(TypeFormat)}", property);
                    }

                    if (property.SetMethod is { } setter && IsVisible(setter))
                    {
                        yield return Make($"{name}.{(setter.IsInitOnly ? "init" : "set")} -> void", property);
                    }

                    break;
                case IFieldSymbol { IsImplicitlyDeclared: true }:
                    break;
                case IFieldSymbol field:
                    var constant = field.HasConstantValue ? " = " + SymbolDisplay.FormatPrimitive(field.ConstantValue!, quoteStrings: true, useHexadecimalNumbers: false) : "";
                    yield return Make($"{field.ToDisplayString(MemberFormat)}{constant} -> {field.Type.ToDisplayString(TypeFormat)}", field);
                    break;
                case IEventSymbol evt:
                    yield return Make($"{evt.ToDisplayString(MemberFormat)} -> {evt.Type.ToDisplayString(TypeFormat)}", evt);
                    break;
            }
        }
    }

    private static string MethodLine(IMethodSymbol method) => $"{method.ToDisplayString(MemberFormat)} -> {method.ReturnType.ToDisplayString(TypeFormat)}";

    /// <summary>The named types a symbol's signature mentions: what a caller has to see to use it.</summary>
    public static IEnumerable<INamedTypeSymbol> SignatureTypes(ISymbol symbol)
    {
        var roots = new List<ITypeSymbol?>();
        switch (symbol)
        {
            case IMethodSymbol m:
                roots.Add(m.ReturnType);
                roots.AddRange(m.Parameters.Select(p => p.Type));
                break;
            case IPropertySymbol p:
                roots.Add(p.Type);
                roots.AddRange(p.Parameters.Select(x => x.Type));
                break;
            case IFieldSymbol f:
                roots.Add(f.Type);
                break;
            case IEventSymbol e:
                roots.Add(e.Type);
                break;
            case INamedTypeSymbol t:
                roots.Add(t.BaseType);
                roots.AddRange(t.Interfaces);
                break;
        }

        return roots.SelectMany(Named);
    }

    private static IEnumerable<INamedTypeSymbol> Named(ITypeSymbol? type)
    {
        switch (type)
        {
            case INamedTypeSymbol named:
                yield return named.OriginalDefinition;
                foreach (var argument in named.TypeArguments)
                {
                    foreach (var inner in Named(argument))
                    {
                        yield return inner;
                    }
                }

                break;
            case IArrayTypeSymbol array:
                foreach (var inner in Named(array.ElementType))
                {
                    yield return inner;
                }

                break;
            case IPointerTypeSymbol pointer:
                foreach (var inner in Named(pointer.PointedAtType))
                {
                    yield return inner;
                }

                break;
        }
    }
}
