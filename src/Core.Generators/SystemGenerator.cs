using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetGE.Core.Generators;

/// <summary>
/// Builds the Systems (ADR 0003): every <c>[System]</c> method gets a generated body that iterates the matching chunks, and the assembly gets a
/// <c>GeneratedSystems.All</c> registry of <c>SystemDescriptor</c>s with the declared access derived from the method's parameters. It also
/// checks the declared access and the ordering constraints at build time and reports each problem under a named diagnostic.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class SystemGenerator : IIncrementalGenerator
{
    private const string SystemAttributeMetadataName = "DotNetGE.Systems.SystemAttribute";
    private const string DescriptorMetadataName = "DotNetGE.Systems.SystemDescriptor";
    private const string SystemsNamespace = "DotNetGE.Systems";
    private const string EcsNamespace = "DotNetGE.Ecs";
    private const string HostingNamespace = "DotNetGE.Hosting";

    private static readonly DiagnosticDescriptor UnknownService = new(
        "DNGECO020",
        "A class parameter of a System must be a Service",
        "System '{0}' parameter '{1}': '{2}' is not a Service; mark the class [Service] (DotNetGE.Hosting) so the Game can register it and the scheduler can order its use, or take only Component, Resource, Event, Entity, CommandBuffer or World parameters",
        "DotNetGE.Systems",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor ConflictingAccess = new(
        "DNGECO021",
        "A System must declare access to a Service, Resource or Event once",
        "System '{0}' declares access to {1} '{2}' more than once; one parameter is its whole access ('ref' is exclusive or write, 'in' is shared or read, and an Event is either sent or read)",
        "DotNetGE.Systems",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor BadShape = new(
        "DNGECO010",
        "A System must be a static, non-generic, void method the registry can reach",
        "[System] method '{0}' {1}",
        "DotNetGE.Systems",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor BadParameter = new(
        "DNGECO011",
        "A System parameter must be a Component, Resource, Service or Event access, an Entity, a CommandBuffer or a World",
        "System '{0}' parameter '{1}': {2}",
        "DotNetGE.Systems",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor DuplicateAccess = new(
        "DNGECO012",
        "A System must declare access to a Component once",
        "System '{0}' declares access to Component '{1}' more than once; one 'ref' (write) or 'in' (read) parameter is its whole access",
        "DotNetGE.Systems",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor FilterConflict = new(
        "DNGECO013",
        "A System's filters must be satisfiable",
        "System '{0}' cannot match any Entity: {1}",
        "DotNetGE.Systems",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor ExclusiveWithQuery = new(
        "DNGECO014",
        "An Exclusive System has whole-World access and no Query",
        "System '{0}' takes the World, which makes it an Exclusive System that runs alone, so it cannot also declare {1}",
        "DotNetGE.Systems",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor TagAccess = new(
        "DNGECO015",
        "A Tag has no data to access",
        "System '{0}' accesses Tag '{1}' by 'ref' or 'in', but a Tag has no data; use [With<{1}>] or [Without<{1}>]",
        "DotNetGE.Systems",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnknownTarget = new(
        "DNGECO016",
        "An ordering constraint should name a System or System Set",
        "System '{0}' is ordered against '{1}', which is neither a System nor a System Set in this assembly; the Schedule rejects it at start-up unless another assembly supplies it",
        "DotNetGE.Systems",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor OrderingCycle = new(
        "DNGECO017",
        "Ordering constraints must not form a cycle",
        "The ordering constraints of Phase {0} form a cycle among, or block, these Systems: {1}",
        "DotNetGE.Systems",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor OtherPhase = new(
        "DNGECO018",
        "An ordering constraint applies within one Phase",
        "System '{0}' (Phase {1}) is ordered against '{2}', which only exists in other Phases",
        "DotNetGE.Systems",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor DuplicateName = new(
        "DNGECO019",
        "System names must be unique",
        "Two Systems are named '{0}'; rename one (overloads are not allowed)",
        "DotNetGE.Systems",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var systems = context.SyntaxProvider
            .ForAttributeWithMetadataName(SystemAttributeMetadataName, static (node, _) => node is MethodDeclarationSyntax, static (ctx, _) => Describe(ctx))
            .Collect();
        var target = context.CompilationProvider
            .Select(static (compilation, _) => compilation.GetTypeByMetadataName(DescriptorMetadataName) is null ? null : Sanitize(compilation.AssemblyName ?? "Assembly"));

        context.RegisterSourceOutput(systems.Combine(target), static (spc, input) => Emit(spc, input.Left, input.Right));
    }

    private static SystemInfo Describe(GeneratorAttributeSyntaxContext context)
    {
        var method = (IMethodSymbol)context.TargetSymbol;
        var syntax = (MethodDeclarationSyntax)context.TargetNode;
        var location = syntax.Identifier.GetLocation();
        var typeName = method.ContainingType.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
        var name = typeName + "." + method.Name;
        var info = new SystemInfo(name, "global::" + typeName + "." + method.Name, location);

        var phaseArgument = context.Attributes[0].ConstructorArguments[0];
        info.Phase = phaseArgument.Type is INamedTypeSymbol phaseType
            ? phaseType.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(f => f.HasConstantValue && Equals(f.ConstantValue, phaseArgument.Value))?.Name ?? "Update"
            : "Update";

        var shape = ShapeProblem(method);
        if (shape is not null)
        {
            info.Add(Diagnostic.Create(BadShape, location, name, shape));
            return info.Seal();
        }

        foreach (var attribute in method.GetAttributes())
        {
            var attributeClass = attribute.AttributeClass;
            if (attributeClass is null || attributeClass.ContainingNamespace.ToDisplayString() != SystemsNamespace)
            {
                continue;
            }

            switch (attributeClass.Name)
            {
                case "BeforeAttribute" when attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Value is string before:
                    info.Before.Add(before);
                    break;
                case "AfterAttribute" when attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Value is string after:
                    info.After.Add(after);
                    break;
                case "InSetAttribute" when attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Value is string set:
                    info.Sets.Add(set);
                    break;
                case "WithAttribute" when attributeClass.TypeArguments.Length == 1:
                    info.With.Add(ComponentName(attributeClass.TypeArguments[0]));
                    break;
                case "WithoutAttribute" when attributeClass.TypeArguments.Length == 1:
                    info.Without.Add(ComponentName(attributeClass.TypeArguments[0]));
                    break;
                case "ChangedAttribute" when attributeClass.TypeArguments.Length == 1:
                    info.Changed.Add(ComponentName(attributeClass.TypeArguments[0]));
                    break;
            }
        }

        foreach (var parameter in method.Parameters)
        {
            DescribeParameter(info, parameter, location);
        }

        Validate(info, location);
        return info.Seal();
    }

    private static string? ShapeProblem(IMethodSymbol method)
    {
        if (!method.IsStatic)
        {
            return "must be static: a System has no instance, its parameters are its whole state";
        }

        if (method.IsGenericMethod)
        {
            return "must not be generic: each System is one concrete method";
        }

        if (!method.ReturnsVoid)
        {
            return "must return void";
        }

        if (method.IsAsync)
        {
            return "must not be async";
        }

        for (ISymbol? symbol = method; symbol is INamedTypeSymbol or IMethodSymbol; symbol = symbol.ContainingType)
        {
            if (symbol.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal)
            {
                return "and every type containing it must be public or internal, so the generated registry can call it";
            }

            if (symbol is INamedTypeSymbol { IsGenericType: true })
            {
                return "must not be inside a generic type";
            }
        }

        return null;
    }

    /// <summary>
    /// Handles the parameters that are not Component access: an Event writer or reader (by value), a Resource (<c>ref</c> writes, <c>in</c> reads) and a
    /// Service (<c>ref</c> is exclusive access, <c>in</c> is shared access, a nullable type is optional). Returns false for a parameter it does not recognise.
    /// </summary>
    private static bool TryDescribeInjected(SystemInfo info, IParameterSymbol parameter, Location location)
    {
        var type = parameter.Type;
        if (type is INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1 } generic
            && generic.ContainingNamespace?.ToDisplayString() == EcsNamespace
            && generic.Name is "EventWriter" or "EventReader")
        {
            var isWriter = generic.Name == "EventWriter";
            var argument = generic.TypeArguments[0];
            if (parameter.RefKind != RefKind.None)
            {
                info.Add(Diagnostic.Create(BadParameter, location, info.Name, parameter.Name, $"an Event {(isWriter ? "writer" : "reader")} is passed by value, without 'ref' or 'in'"));
                return true;
            }

            if (!IsEvent(argument))
            {
                info.Add(Diagnostic.Create(BadParameter, location, info.Name, parameter.Name, $"'{argument.ToDisplayString()}' is not an [Event] struct"));
                return true;
            }

            var eventName = ComponentName(argument);
            if (info.Parameters.Any(p => p.Kind is ParameterKind.EventSend or ParameterKind.EventRead && p.Component == eventName))
            {
                info.Add(Diagnostic.Create(ConflictingAccess, location, info.Name, "Event", eventName));
                return true;
            }

            info.Parameters.Add(new ParameterInfo(isWriter ? ParameterKind.EventSend : ParameterKind.EventRead, eventName, 0));
            return true;
        }

        if (parameter.RefKind is RefKind.Ref or RefKind.In or RefKind.RefReadOnlyParameter && IsResource(type))
        {
            var resourceName = ComponentName(type);
            if (info.Parameters.Any(p => p.Kind is ParameterKind.ResourceRead or ParameterKind.ResourceWrite && p.Component == resourceName))
            {
                info.Add(Diagnostic.Create(ConflictingAccess, location, info.Name, "Resource", resourceName));
                return true;
            }

            info.Parameters.Add(new ParameterInfo(parameter.RefKind == RefKind.Ref ? ParameterKind.ResourceWrite : ParameterKind.ResourceRead, resourceName, 0));
            return true;
        }

        if (type.TypeKind is TypeKind.Class or TypeKind.Interface && type.SpecialType == SpecialType.None)
        {
            if (!IsService(type))
            {
                info.Add(Diagnostic.Create(UnknownService, location, info.Name, parameter.Name, type.ToDisplayString()));
                return true;
            }

            if (parameter.RefKind == RefKind.None)
            {
                info.Add(Diagnostic.Create(BadParameter, location, info.Name, parameter.Name, $"Service '{type.ToDisplayString()}' must be passed by 'in' (shared access) or 'ref' (exclusive access) so the System's access is declared"));
                return true;
            }

            var serviceName = ComponentName(type.WithNullableAnnotation(NullableAnnotation.NotAnnotated));
            if (info.Parameters.Any(p => p.Kind is ParameterKind.ServiceShared or ParameterKind.ServiceExclusive && p.Component == serviceName))
            {
                info.Add(Diagnostic.Create(ConflictingAccess, location, info.Name, "Service", serviceName));
                return true;
            }

            var exclusive = parameter.RefKind == RefKind.Ref;
            info.Parameters.Add(new ParameterInfo(exclusive ? ParameterKind.ServiceExclusive : ParameterKind.ServiceShared, serviceName, 0, parameter.NullableAnnotation == NullableAnnotation.Annotated));
            return true;
        }

        return false;
    }

    private static bool IsResource(ITypeSymbol type) =>
        type.IsValueType
        && !type.IsRefLikeType
        && (type.GetAttributes().Any(a => a.AttributeClass is { Name: "ResourceAttribute" } c && c.ContainingNamespace.ToDisplayString() == EcsNamespace)
            || type.AllInterfaces.Any(i => i.Name == "IResource" && i.ContainingNamespace.ToDisplayString() == EcsNamespace));

    private static bool IsEvent(ITypeSymbol type) =>
        type.IsValueType
        && !type.IsRefLikeType
        && (type.GetAttributes().Any(a => a.AttributeClass is { Name: "EventAttribute" } c && c.ContainingNamespace.ToDisplayString() == EcsNamespace)
            || type.AllInterfaces.Any(i => i.Name == "IEvent" && i.ContainingNamespace.ToDisplayString() == EcsNamespace));

    private const string ActionStatesName = "DotNetGE.Input.ActionStates";

    private static bool IsService(ITypeSymbol type)
    {
        // The Action State is the one object a System takes that is a Resource of its World instead of a Service of the Game (ADR 0034); it is accessed the same way.
        if (type is { Name: "ActionStates", TypeKind: TypeKind.Class } && type.ContainingNamespace?.ToDisplayString() == "DotNetGE.Input")
        {
            return true;
        }

        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.GetAttributes().Any(a => a.AttributeClass is { Name: "ServiceAttribute" } c && c.ContainingNamespace.ToDisplayString() == HostingNamespace))
            {
                return true;
            }
        }

        return false;
    }

    private static void DescribeParameter(SystemInfo info, IParameterSymbol parameter, Location location)
    {
        var type = parameter.Type;
        var typeNamespace = type.ContainingNamespace?.ToDisplayString();
        if (parameter.RefKind == RefKind.None && typeNamespace == EcsNamespace && type.Name is "World" or "CommandBuffer" or "Entity")
        {
            // handled below
        }
        else if (TryDescribeInjected(info, parameter, location))
        {
            return;
        }

        if (parameter.RefKind == RefKind.None && typeNamespace == EcsNamespace)
        {
            switch (type.Name)
            {
                case "World" when type.TypeKind == TypeKind.Class:
                    SetOnce(info, parameter, location, ParameterKind.World);
                    return;
                case "CommandBuffer" when type.TypeKind == TypeKind.Class:
                    SetOnce(info, parameter, location, ParameterKind.Commands);
                    return;
                case "Entity" when type.TypeKind == TypeKind.Struct:
                    SetOnce(info, parameter, location, ParameterKind.Entity);
                    return;
            }
        }

        if (parameter.RefKind is RefKind.Ref or RefKind.In or RefKind.RefReadOnlyParameter)
        {
            if (!IsComponent(type))
            {
                info.Add(Diagnostic.Create(BadParameter, location, info.Name, parameter.Name, $"'{type.ToDisplayString()}' is not a [Component] struct"));
                return;
            }

            var componentName = ComponentName(type);
            var isTag = type.IsValueType && !type.GetMembers().OfType<IFieldSymbol>().Any(f => !f.IsStatic && !f.IsConst);
            if (isTag)
            {
                info.Add(Diagnostic.Create(TagAccess, location, info.Name, componentName));
                return;
            }

            var write = parameter.RefKind == RefKind.Ref;
            if (info.Reads.Contains(componentName) || info.Writes.Contains(componentName))
            {
                info.Add(Diagnostic.Create(DuplicateAccess, location, info.Name, componentName));
                return;
            }

            (write ? info.Writes : info.Reads).Add(componentName);
            info.Parameters.Add(new ParameterInfo(write ? ParameterKind.Write : ParameterKind.Read, componentName, info.Columns++));
            return;
        }

        info.Add(Diagnostic.Create(
            BadParameter,
            location,
            info.Name,
            parameter.Name,
            IsComponent(type)
                ? $"Component '{type.ToDisplayString()}' must be passed by 'ref' (write) or 'in' (read) so the System's access is declared"
                : $"'{type.ToDisplayString()}' cannot be injected; use 'ref'/'in' Component, Resource or Service parameters, EventWriter<T> or EventReader<T>, Entity, CommandBuffer or World"));
    }

    private static void SetOnce(SystemInfo info, IParameterSymbol parameter, Location location, ParameterKind kind)
    {
        if (info.Parameters.Any(p => p.Kind == kind))
        {
            info.Add(Diagnostic.Create(BadParameter, location, info.Name, parameter.Name, $"a System takes at most one {kind} parameter"));
            return;
        }

        info.Parameters.Add(new ParameterInfo(kind, string.Empty, 0));
    }

    private static void Validate(SystemInfo info, Location location)
    {
        foreach (var component in info.With.Intersect(info.Without))
        {
            info.Add(Diagnostic.Create(FilterConflict, location, info.Name, $"it requires and forbids '{component}' ([With] and [Without])"));
        }

        foreach (var component in info.Without.Where(c => info.Reads.Contains(c) || info.Writes.Contains(c)).Except(info.With))
        {
            info.Add(Diagnostic.Create(FilterConflict, location, info.Name, $"it accesses '{component}' and also forbids it with [Without]"));
        }

        if (info.Parameters.Any(p => p.Kind == ParameterKind.World))
        {
            var extras = new List<string>();
            if (info.Reads.Count + info.Writes.Count > 0)
            {
                extras.Add("Component access");
            }

            if (info.Parameters.Any(p => p.Kind == ParameterKind.Entity))
            {
                extras.Add("an Entity parameter");
            }

            if (info.With.Count + info.Without.Count + info.Changed.Count > 0)
            {
                extras.Add("[With]/[Without]/[Changed] filters");
            }

            if (extras.Count > 0)
            {
                info.Add(Diagnostic.Create(ExclusiveWithQuery, location, info.Name, string.Join(" or ", extras)));
            }
        }
    }

    private static bool IsComponent(ITypeSymbol type) =>
        type.IsValueType
        && !type.IsRefLikeType
        && (type.GetAttributes().Any(a => a.AttributeClass is { Name: "ComponentAttribute" } c && c.ContainingNamespace.ToDisplayString() == EcsNamespace)
            || type.AllInterfaces.Any(i => i.Name == "IComponent" && i.ContainingNamespace.ToDisplayString() == EcsNamespace));

    private static string ComponentName(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

    private static void Emit(SourceProductionContext context, ImmutableArray<SystemInfo> found, string? targetNamespace)
    {
        var valid = new List<SystemInfo>();
        foreach (var info in found.OrderBy(s => s.Name, StringComparer.Ordinal))
        {
            foreach (var diagnostic in info.Diagnostics)
            {
                context.ReportDiagnostic(diagnostic);
            }

            if (info.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
            {
                continue;
            }

            if (valid.Count > 0 && valid[valid.Count - 1].Name == info.Name)
            {
                context.ReportDiagnostic(Diagnostic.Create(DuplicateName, info.Location, info.Name));
                continue;
            }

            valid.Add(info);
        }

        CheckOrdering(context, valid);

        if (targetNamespace is null)
        {
            return;
        }

        context.AddSource("GeneratedSystems.g.cs", RegistrySource(targetNamespace, valid));
    }

    private static void CheckOrdering(SourceProductionContext context, List<SystemInfo> valid)
    {
        foreach (var phase in valid.Select(s => s.Phase).Distinct().OrderBy(p => p, StringComparer.Ordinal))
        {
            var members = valid.Where(s => s.Phase == phase).ToList();
            var mustPrecede = new bool[members.Count, members.Count];
            for (var i = 0; i < members.Count; i++)
            {
                foreach (var target in members[i].Before)
                {
                    foreach (var j in Resolve(context, valid, members, i, target))
                    {
                        mustPrecede[i, j] = true;
                    }
                }

                foreach (var target in members[i].After)
                {
                    foreach (var j in Resolve(context, valid, members, i, target))
                    {
                        mustPrecede[j, i] = true;
                    }
                }
            }

            var placed = new bool[members.Count];
            for (var step = 0; step < members.Count; step++)
            {
                var pick = -1;
                for (var candidate = 0; candidate < members.Count && pick < 0; candidate++)
                {
                    if (placed[candidate])
                    {
                        continue;
                    }

                    var ready = true;
                    for (var other = 0; other < members.Count && ready; other++)
                    {
                        ready = placed[other] || !mustPrecede[other, candidate];
                    }

                    if (ready)
                    {
                        pick = candidate;
                    }
                }

                if (pick < 0)
                {
                    var blocked = members.Where((_, i) => !placed[i]).ToList();
                    context.ReportDiagnostic(Diagnostic.Create(OrderingCycle, blocked[0].Location, phase, string.Join(", ", blocked.Select(b => b.Name))));
                    break;
                }

                placed[pick] = true;
            }
        }
    }

    private static List<int> Resolve(SourceProductionContext context, List<SystemInfo> all, List<SystemInfo> members, int owner, string target)
    {
        var system = members[owner];
        var anywhere = false;
        var matched = new List<int>();
        foreach (var candidate in all)
        {
            if (!Matches(candidate, target))
            {
                continue;
            }

            anywhere = true;
            if (candidate.Phase == system.Phase && !ReferenceEquals(candidate, system))
            {
                matched.Add(members.IndexOf(candidate));
            }
        }

        if (!anywhere)
        {
            context.ReportDiagnostic(Diagnostic.Create(UnknownTarget, system.Location, system.Name, target));
        }
        else if (matched.Count == 0 && !Matches(system, target))
        {
            context.ReportDiagnostic(Diagnostic.Create(OtherPhase, system.Location, system.Name, system.Phase, target));
        }

        return matched;
    }

    /// <summary>The same resolution as <c>Schedule</c>: a trailing, dot-aligned part of the full name, or a System Set name.</summary>
    private static bool Matches(SystemInfo candidate, string target)
    {
        var name = candidate.Name;
        if (name.Length >= target.Length && name.EndsWith(target, StringComparison.Ordinal) && (name.Length == target.Length || name[name.Length - target.Length - 1] == '.'))
        {
            return true;
        }

        return candidate.Sets.Contains(target);
    }

    private static string RegistrySource(string targetNamespace, List<SystemInfo> systems)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated/>\n#nullable enable\n\n");
        text.Append("namespace ").Append(targetNamespace).Append("\n{\n");
        text.Append("    /// <summary>The descriptors of the [System] methods in this assembly, sorted by full name, which is their registration order.</summary>\n");
        text.Append("    public static class GeneratedSystems\n    {\n");
        text.Append("        /// <summary>Every System descriptor in this assembly.</summary>\n");
        text.Append("        public static global::System.Collections.Generic.IReadOnlyList<global::DotNetGE.Systems.SystemDescriptor> All { get; } = new global::DotNetGE.Systems.SystemDescriptor[]\n        {\n");
        for (var i = 0; i < systems.Count; i++)
        {
            DescriptorSource(text, systems[i], i);
        }

        text.Append("        };\n");
        for (var i = 0; i < systems.Count; i++)
        {
            text.Append('\n');
            RunSource(text, systems[i], i);
        }

        text.Append("    }\n}\n");
        return text.ToString();
    }

    private static void DescriptorSource(StringBuilder text, SystemInfo system, int index)
    {
        text.Append("            new global::DotNetGE.Systems.SystemDescriptor(\n");
        text.Append("                ").Append(Literal(system.Name)).Append(",\n");
        text.Append("                global::DotNetGE.Systems.Phase.").Append(system.Phase).Append(",\n");
        text.Append("                Run").Append(index).Append(",\n");
        AppendComponents(text, "reads", system.Reads);
        AppendComponents(text, "writes", system.Writes);
        text.Append("                hasQuery: ").Append(system.HasQuery ? "true" : "false").Append(",\n");
        text.Append("                isExclusive: ").Append(system.IsExclusive ? "true" : "false").Append(",\n");
        text.Append("                usesCommands: ").Append(system.UsesCommands ? "true" : "false");
        AppendStrings(text, "sets", system.Sets);
        AppendStrings(text, "before", system.Before);
        AppendStrings(text, "after", system.After);
        AppendAccess(text, "resourceReads", system, ParameterKind.ResourceRead, isType: false);
        AppendAccess(text, "resourceWrites", system, ParameterKind.ResourceWrite, isType: false);
        AppendAccess(text, "eventSends", system, ParameterKind.EventSend, isType: false);
        AppendAccess(text, "eventReads", system, ParameterKind.EventRead, isType: false);
        AppendAccess(text, "serviceShared", system, ParameterKind.ServiceShared, isType: true);
        AppendAccess(text, "serviceExclusive", system, ParameterKind.ServiceExclusive, isType: true);
        text.Append("),\n");
    }

    /// <summary>Appends the declared Resource, Event or Service access of a System as one named argument; nothing for a System without any, so Systems that never used them generate what they always did.</summary>
    private static void AppendAccess(StringBuilder text, string argument, SystemInfo system, ParameterKind kind, bool isType)
    {
        var names = system.Parameters.Where(p => p.Kind == kind).Select(p => p.Component).ToList();
        if (names.Count == 0)
        {
            return;
        }

        text.Append(",\n                ").Append(argument).Append(": new ");
        text.Append(isType ? "global::System.Type[] { " : "global::DotNetGE.Ecs.ComponentDescriptor[] { ");
        text.Append(string.Join(", ", names.Select(n => isType ? "typeof(global::" + n + ")" : "global::" + n + ".Descriptor")));
        text.Append(" }");
    }

    /// <summary>The statements that look up the Services, Resources and Events of a System once, before it visits any Entity.</summary>
    private static void AppendInjection(StringBuilder text, SystemInfo system, string indent)
    {
        for (var i = 0; i < system.Parameters.Count; i++)
        {
            var p = system.Parameters[i];
            switch (p.Kind)
            {
                case ParameterKind.ServiceShared:
                case ParameterKind.ServiceExclusive:
                    if (p.Component == ActionStatesName)
                    {
                        text.Append(indent).Append("var service").Append(i).Append(" = world.").Append(p.Optional ? "FindActionStates" : "GetActionStates").Append("();\n");
                        break;
                    }

                    text.Append(indent).Append("var service").Append(i).Append(" = world.").Append(p.Optional ? "FindService" : "GetService").Append("<global::").Append(p.Component).Append(">();\n");
                    break;
                case ParameterKind.ResourceRead:
                case ParameterKind.ResourceWrite:
                    text.Append(indent).Append("ref var resource").Append(i).Append(" = ref world.GetResource<global::").Append(p.Component).Append(">();\n");
                    break;
                case ParameterKind.EventSend:
                    text.Append(indent).Append("var writer").Append(i).Append(" = world.GetEventWriter<global::").Append(p.Component).Append(">();\n");
                    break;
                case ParameterKind.EventRead:
                    text.Append(indent).Append("var reader").Append(i).Append(" = world.GetEventReader<global::").Append(p.Component).Append(">();\n");
                    break;
            }
        }
    }

    /// <summary>The argument that passes parameter <paramref name="index"/> of a System; <paramref name="row"/> is the Entity-loop form of a Component or Entity argument.</summary>
    private static string Argument(SystemInfo system, int index)
    {
        var p = system.Parameters[index];
        return p.Kind switch
        {
            ParameterKind.World => "world",
            ParameterKind.Commands => "commands!",
            ParameterKind.Write => "ref column" + p.Column + "[i]",
            ParameterKind.Read => "in column" + p.Column + "[i]",
            ParameterKind.Entity => "entities[i]",
            ParameterKind.ServiceShared => "in service" + index,
            ParameterKind.ServiceExclusive => "ref service" + index,
            ParameterKind.ResourceRead => "in resource" + index,
            ParameterKind.ResourceWrite => "ref resource" + index,
            ParameterKind.EventSend => "writer" + index,
            _ => "reader" + index,
        };
    }

    private static void AppendComponents(StringBuilder text, string argument, List<string> components)
    {
        if (components.Count == 0)
        {
            return;
        }

        text.Append("                ").Append(argument).Append(": new global::DotNetGE.Ecs.ComponentDescriptor[] { ");
        text.Append(string.Join(", ", components.Select(c => "global::" + c + ".Descriptor")));
        text.Append(" },\n");
    }

    private static void AppendStrings(StringBuilder text, string argument, List<string> values)
    {
        if (values.Count == 0)
        {
            return;
        }

        text.Append(",\n                ").Append(argument).Append(": new string[] { ").Append(string.Join(", ", values.Select(Literal))).Append(" }");
    }

    private static void RunSource(StringBuilder text, SystemInfo system, int index)
    {
        text.Append("        private static void Run").Append(index).Append("(global::DotNetGE.Ecs.World world, global::DotNetGE.Ecs.CommandBuffer? commands)\n        {\n");
        AppendInjection(text, system, "            ");
        if (!system.HasQuery || system.IsExclusive)
        {
            var arguments = string.Join(", ", Enumerable.Range(0, system.Parameters.Count).Select(i => Argument(system, i)));
            text.Append("            ").Append(system.Call).Append('(').Append(arguments).Append(");\n        }\n");
            return;
        }

        var required = system.Reads.Concat(system.Writes).Concat(system.With).Concat(system.Changed).Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
        var hasEntity = system.Parameters.Any(p => p.Kind == ParameterKind.Entity);
        text.Append("            var archetypeCount = world.ArchetypeCount;\n");
        text.Append("            for (var a = 0; a < archetypeCount; a++)\n            {\n");
        text.Append("                var archetype = world.GetArchetype(a);\n");
        var conditions = required.Select(c => "!archetype.Has(global::" + c + ".Descriptor)").Concat(system.Without.Select(c => "archetype.Has(global::" + c + ".Descriptor)")).ToList();
        if (system.Writes.Count > 0)
        {
            // While a Prediction Set is re-run, a write Query only visits Predicted Entities (ADR 0013).
            conditions.Add("!global::DotNetGE.Systems.SystemContext.AllowsWrite(archetype)");
        }

        if (conditions.Count > 0)
        {
            text.Append("                if (").Append(string.Join(" || ", conditions)).Append(")\n                {\n                    continue;\n                }\n\n");
        }

        text.Append("                var chunkCount = archetype.ChunkCount;\n");
        text.Append("                for (var c = 0; c < chunkCount; c++)\n                {\n");
        text.Append("                    var chunk = archetype.GetChunk(c);\n");
        foreach (var changed in system.Changed)
        {
            // The Changed filter (ADR 0013): skip the chunk unless the column was stamped after this System last ran.
            text.Append("                    if (!chunk.Changed<global::").Append(changed).Append(">(global::DotNetGE.Systems.SystemContext.LastRunVersion))\n                    {\n                        continue;\n                    }\n\n");
        }

        text.Append("                    var count = chunk.Count;\n");
        if (hasEntity)
        {
            text.Append("                    var entities = chunk.Entities;\n");
        }

        foreach (var parameter in system.Parameters.Where(p => p.Kind is ParameterKind.Read or ParameterKind.Write))
        {
            text.Append("                    var column").Append(parameter.Column).Append(" = chunk.GetColumn<global::").Append(parameter.Component).Append(">();\n");
        }

        text.Append("                    for (var i = 0; i < count; i++)\n                    {\n");
        var arguments2 = string.Join(", ", Enumerable.Range(0, system.Parameters.Count).Select(i => Argument(system, i)));
        text.Append("                        ").Append(system.Call).Append('(').Append(arguments2).Append(");\n");
        text.Append("                    }\n                }\n            }\n        }\n");
    }

    private static string Literal(string value) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(value, quote: true);

    private static string Sanitize(string assemblyName)
    {
        var text = new StringBuilder(assemblyName.Length);
        foreach (var c in assemblyName)
        {
            text.Append(char.IsLetterOrDigit(c) || c == '_' || c == '.' ? c : '_');
        }

        var result = text.ToString();
        return result.Length == 0 || char.IsDigit(result[0]) ? "_" + result : result;
    }

    private enum ParameterKind
    {
        Read,
        Write,
        Entity,
        Commands,
        World,
        ServiceShared,
        ServiceExclusive,
        ResourceRead,
        ResourceWrite,
        EventSend,
        EventRead,
    }

    private sealed class ParameterInfo
    {
        public ParameterInfo(ParameterKind kind, string component, int column, bool optional = false)
        {
            Kind = kind;
            Component = component;
            Column = column;
            Optional = optional;
        }

        /// <summary>True for a nullable Service parameter: it is null when the Game has not registered the Service.</summary>
        public bool Optional { get; }

        public ParameterKind Kind { get; }

        public string Component { get; }

        public int Column { get; }
    }

    /// <summary>One System as found in source. It is built once per method and then sealed, and it compares by content so the incremental pipeline can cache it.</summary>
    private sealed class SystemInfo : IEquatable<SystemInfo>
    {
        private string _key = string.Empty;

        public SystemInfo(string name, string call, Location location)
        {
            Name = name;
            Call = call;
            Location = location;
        }

        public string Name { get; }

        public string Call { get; }

        public Location Location { get; }

        public string Phase { get; set; } = "Update";

        public int Columns { get; set; }

        public List<string> Reads { get; } = [];

        public List<string> Writes { get; } = [];

        public List<string> With { get; } = [];

        public List<string> Without { get; } = [];

        public List<string> Changed { get; } = [];

        public List<string> Sets { get; } = [];

        public List<string> Before { get; } = [];

        public List<string> After { get; } = [];

        public List<ParameterInfo> Parameters { get; } = [];

        public List<Diagnostic> Diagnostics { get; } = [];

        public bool IsExclusive => Parameters.Any(p => p.Kind == ParameterKind.World);

        public bool UsesCommands => Parameters.Any(p => p.Kind == ParameterKind.Commands);

        public bool HasQuery => IsExclusive || Reads.Count + Writes.Count + With.Count + Without.Count + Changed.Count > 0 || Parameters.Any(p => p.Kind == ParameterKind.Entity);

        public void Add(Diagnostic diagnostic) => Diagnostics.Add(diagnostic);

        public SystemInfo Seal()
        {
            _key = string.Join(
                "|",
                Name,
                Phase,
                string.Join(",", Reads),
                string.Join(",", Writes),
                string.Join(",", With),
                string.Join(",", Without),
                string.Join(",", Changed),
                string.Join(",", Sets),
                string.Join(",", Before),
                string.Join(",", After),
                string.Join(",", Parameters.Select(p => p.Kind + ":" + p.Component + ":" + p.Column + ":" + p.Optional)),
                string.Join(",", Diagnostics.Select(d => d.Id + d.GetMessage())));
            return this;
        }

        public bool Equals(SystemInfo? other) => other is not null && _key == other._key && Location.Equals(other.Location);

        public override bool Equals(object? obj) => Equals(obj as SystemInfo);

        public override int GetHashCode() => _key.GetHashCode();
    }
}
