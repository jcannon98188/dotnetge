using System;
using System.Collections.Generic;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Scenes;

/// <summary>
/// Bakes a Scene (ADR 0023) after the game's C# has compiled: it checks every Component type, field and value against the compiled descriptors and writes
/// the layout-checked binary form the runtime loads. The bake is a pure function of the Scene, the Components and the nested Scenes, so the same inputs always give the
/// same bytes.
/// </summary>
[UnstableApi]
public static class SceneBaker
{
    /// <summary>Reads Scene text and bakes it; a syntax error is reported as a diagnostic like any other problem.</summary>
    /// <param name="path">The Scene Asset's path, as diagnostics name it.</param>
    /// <param name="text">The Scene text.</param>
    /// <param name="catalog">The Components of the compiled game.</param>
    /// <param name="resolveNested">Finds the Scene at a path another Scene nests; null when there is no such Scene.</param>
    public static SceneBakeResult Bake(string path, string text, ComponentCatalog catalog, Func<string, SceneDocument?>? resolveNested = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        var diagnostics = new List<SceneDiagnostic>();
        if (!SceneText.TryParse(path, text, out var document, diagnostics))
        {
            return Failed(diagnostics);
        }

        return Bake(path, document, catalog, resolveNested);
    }

    /// <summary>Bakes a Scene document, such as the one a <see cref="SceneBuilder"/> made.</summary>
    /// <param name="path">The Scene Asset's path, as diagnostics name it.</param>
    /// <param name="document">The Scene.</param>
    /// <param name="catalog">The Components of the compiled game.</param>
    /// <param name="resolveNested">Finds the Scene at a path another Scene nests; null when there is no such Scene.</param>
    public static SceneBakeResult Bake(string path, SceneDocument document, ComponentCatalog catalog, Func<string, SceneDocument?>? resolveNested = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(catalog);
        var context = new Context(catalog, resolveNested, []);
        var stack = new List<ulong> { AssetId.FromPath(path).Value };
        var baked = new Baking(context, path, document, stack);
        baked.Run();
        if (context.Diagnostics.Count > 0)
        {
            return Failed(context.Diagnostics);
        }

        var dataDependencies = new List<AssetId>();
        foreach (var id in baked.DataDependencies)
        {
            dataDependencies.Add(new AssetId(id));
        }

        var referenceDependencies = new List<AssetId>();
        foreach (var id in baked.ReferenceDependencies)
        {
            referenceDependencies.Add(new AssetId(id));
        }

        return new SceneBakeResult(baked.Write(), [], dataDependencies, referenceDependencies);
    }

    private static SceneBakeResult Failed(ICollection<SceneDiagnostic> diagnostics)
    {
        var copy = new SceneDiagnostic[diagnostics.Count];
        diagnostics.CopyTo(copy, 0);
        return new SceneBakeResult([], copy, [], []);
    }

    private sealed class Context
    {
        public Context(ComponentCatalog catalog, Func<string, SceneDocument?>? resolve, List<SceneDiagnostic> diagnostics)
        {
            Catalog = catalog;
            Resolve = resolve;
            Diagnostics = diagnostics;
        }

        public ComponentCatalog Catalog { get; }

        public Func<string, SceneDocument?>? Resolve { get; }

        public List<SceneDiagnostic> Diagnostics { get; }
    }

    private sealed class BakedComponent
    {
        public BakedComponent(ComponentDescriptor descriptor)
        {
            Descriptor = descriptor;
        }

        public ComponentDescriptor Descriptor { get; }

        public List<FieldWrite> Writes { get; } = [];
    }

    private sealed class BakedOverride
    {
        public BakedOverride(string path, ComponentDescriptor component, string field, FieldWrite write)
        {
            Path = path;
            Component = component;
            Field = field;
            Write = write;
        }

        public string Path { get; }

        public ComponentDescriptor Component { get; }

        public string Field { get; }

        public FieldWrite Write { get; }
    }

    private sealed class BakedNode
    {
        public string? Name { get; set; }

        public int Parent { get; set; } = -1;

        public string? ScenePath { get; set; }

        public ulong SceneId { get; set; }

        public List<BakedComponent> Components { get; } = [];

        public List<BakedOverride> Overrides { get; } = [];
    }

    private sealed class Baking
    {
        private readonly Context _context;
        private readonly string _path;
        private readonly SceneDocument _document;
        private readonly List<ulong> _stack;
        private readonly Dictionary<string, int> _names = new(StringComparer.Ordinal);
        private readonly List<string> _strings = [];
        private readonly Dictionary<string, int> _stringIndex = new(StringComparer.Ordinal);
        private readonly Dictionary<ulong, ComponentDescriptor> _used = [];
        private readonly List<BakedNode> _nodes = [];

        public Baking(Context context, string path, SceneDocument document, List<ulong> stack)
        {
            _context = context;
            _path = path;
            _document = document;
            _stack = stack;
        }

        public SortedSet<ulong> DataDependencies { get; } = [];

        public SortedSet<ulong> ReferenceDependencies { get; } = [];

        public void Run()
        {
            var nodes = _document.Nodes;
            for (var i = 0; i < nodes.Count; i++)
            {
                var name = nodes[i].Name;
                if (name is null)
                {
                    continue;
                }

                if (name.Length == 0 || name.Contains('/', StringComparison.Ordinal))
                {
                    Report(SceneDiagnostic.InvalidValue, $"The name '{name}' of an Entity must not be empty or contain '/'.");
                }
                else if (!_names.TryAdd(name, i))
                {
                    Report(SceneDiagnostic.DuplicateName, $"Two Entities are named '{name}'.");
                }
            }

            for (var i = 0; i < nodes.Count; i++)
            {
                _nodes.Add(BakeNode(i, nodes[i]));
            }

            CheckParentCycles();
        }

        public byte[] Write()
        {
            var writer = new ByteWriter();
            var components = new List<ComponentDescriptor>(_used.Values);
            components.Sort(static (a, b) => a.StableId.CompareTo(b.StableId));

            writer.U32(SceneFormat.Magic);
            writer.I32(SceneFormat.Version);
            writer.I32(_strings.Count);
            foreach (var text in _strings)
            {
                writer.String(text);
            }

            writer.I32(components.Count);
            foreach (var descriptor in components)
            {
                writer.U64(descriptor.StableId);
                writer.String(descriptor.Name);
                writer.I32(descriptor.Size);
                writer.U64(descriptor.LayoutHash);
            }

            writer.I32(_nodes.Count);
            foreach (var node in _nodes)
            {
                writer.I32(node.Name is null ? -1 : _stringIndex[node.Name]);
                writer.I32(node.Parent);
                if (node.ScenePath is null)
                {
                    writer.U8(SceneFormat.EntityNode);
                    writer.I32(node.Components.Count);
                    foreach (var component in node.Components)
                    {
                        writer.U64(component.Descriptor.StableId);
                        writer.I32(component.Writes.Count);
                        foreach (var write in component.Writes)
                        {
                            WriteField(writer, write);
                        }
                    }
                }
                else
                {
                    writer.U8(SceneFormat.NestedNode);
                    writer.U64(node.SceneId);
                    writer.I32(_stringIndex[node.ScenePath]);
                    writer.I32(node.Overrides.Count);
                    foreach (var item in node.Overrides)
                    {
                        writer.I32(_stringIndex[item.Path]);
                        writer.U64(item.Component.StableId);
                        writer.I32(_stringIndex[item.Field]);
                        WriteField(writer, item.Write);
                    }
                }
            }

            return writer.ToArray();
        }

        private static void WriteField(ByteWriter writer, FieldWrite write)
        {
            writer.I32(write.Offset);
            writer.I32(write.Size);
            writer.U8((byte)write.Kind);
            writer.U64(write.Payload);
        }

        private BakedNode BakeNode(int ordinal, SceneNode source)
        {
            var node = new BakedNode { Name = source.Name };
            var label = Describe(ordinal, source);
            if (source.Name is not null && _names.TryGetValue(source.Name, out var owner) && owner == ordinal)
            {
                Intern(source.Name);
            }
            else
            {
                node.Name = null;
            }

            if (source.Parent is not null)
            {
                if (_names.TryGetValue(source.Parent, out var parent))
                {
                    node.Parent = parent;
                }
                else
                {
                    Report(SceneDiagnostic.UnknownEntity, $"{label}: the parent '{source.Parent}' is not an Entity of the Scene.");
                }
            }

            if (source.Scene is null)
            {
                BakeEntity(label, source, node);
            }
            else
            {
                BakeNested(label, source, node);
            }

            return node;
        }

        private void BakeEntity(string label, SceneNode source, BakedNode node)
        {
            if (source.Overrides.Count > 0)
            {
                Report(SceneDiagnostic.InvalidOverride, $"{label}: only a nested Scene takes overrides.");
            }

            var seen = new HashSet<ulong>();
            foreach (var component in source.Components)
            {
                if (!_context.Catalog.TryGetByName(component.Type, out var descriptor))
                {
                    Report(SceneDiagnostic.UnknownComponentType, $"{label}: the Component type '{component.Type}' does not exist in the game. Check the name, or compile the game before baking.");
                    continue;
                }

                if (!seen.Add(descriptor.StableId))
                {
                    Report(SceneDiagnostic.DuplicateComponent, $"{label}: the Component '{component.Type}' is listed twice.");
                    continue;
                }

                _used[descriptor.StableId] = descriptor;
                var baked = new BakedComponent(descriptor);
                var byField = new Dictionary<string, FieldWrite>(StringComparer.Ordinal);
                foreach (var pair in component.Fields)
                {
                    if (TryBakeValue(label, descriptor, pair.Key, pair.Value, out var write))
                    {
                        byField[pair.Key] = write;
                    }
                }

                baked.Writes.AddRange(byField.Values);
                baked.Writes.Sort(static (a, b) => a.Offset.CompareTo(b.Offset));
                node.Components.Add(baked);
            }

            node.Components.Sort(static (a, b) => a.Descriptor.StableId.CompareTo(b.Descriptor.StableId));
        }

        private void BakeNested(string label, SceneNode source, BakedNode node)
        {
            if (source.Components.Count > 0)
            {
                Report(SceneDiagnostic.InvalidValue, $"{label}: a nested Scene node cannot also list Components; put them on the nested Scene's own Entities.");
            }

            var scenePath = source.Scene!;
            var normalized = AssetPaths.Normalize(scenePath);
            var reason = AssetPaths.Validate(normalized);
            if (reason is not null)
            {
                Report(SceneDiagnostic.MissingScene, $"{label}: '{scenePath}' is not a valid Scene path: {reason}");
                return;
            }

            var id = AssetPaths.Hash(normalized);
            node.ScenePath = normalized;
            node.SceneId = id;
            Intern(normalized);
            DataDependencies.Add(id);

            if (_stack.Contains(id))
            {
                Report(SceneDiagnostic.NestingCycle, $"{label}: nesting '{normalized}' would make the Scene contain itself.");
                return;
            }

            var nested = _context.Resolve?.Invoke(normalized) ?? _context.Resolve?.Invoke(scenePath);
            if (nested is null)
            {
                Report(SceneDiagnostic.MissingScene, $"{label}: the nested Scene '{normalized}' was not found.");
                return;
            }

            _stack.Add(id);
            new Baking(_context, normalized, nested, _stack).Run();
            _stack.RemoveAt(_stack.Count - 1);

            foreach (var item in source.Overrides)
            {
                BakeOverride(label, nested, item, node);
            }
        }

        private void BakeOverride(string label, SceneDocument nested, SceneOverride item, BakedNode node)
        {
            var where = $"{label}: the override of '{item.Entity}' {item.Component}.{item.Field}";
            if (!TryFindOverrideTarget(nested, item.Entity, out var target, out var problem))
            {
                Report(SceneDiagnostic.InvalidOverride, $"{where} {problem}");
                return;
            }

            if (!_context.Catalog.TryGetByName(item.Component, out var descriptor))
            {
                Report(SceneDiagnostic.UnknownComponentType, $"{where} names the Component type '{item.Component}', which does not exist in the game.");
                return;
            }

            if (!target.Components.Exists(c => string.Equals(c.Type, item.Component, StringComparison.Ordinal)))
            {
                Report(SceneDiagnostic.InvalidOverride, $"{where}: the Entity '{item.Entity}' has no {item.Component}; an override changes a value and cannot add a Component.");
                return;
            }

            _used[descriptor.StableId] = descriptor;
            if (TryBakeValue(where, descriptor, item.Field, item.Value, out var write))
            {
                Intern(item.Entity);
                Intern(item.Field);
                node.Overrides.Add(new BakedOverride(item.Entity, descriptor, item.Field, write));
            }
        }

        private bool TryFindOverrideTarget(SceneDocument document, string path, out SceneNode target, out string problem)
        {
            target = null!;
            problem = string.Empty;
            var segments = path.Split('/');
            var current = document;
            for (var i = 0; i < segments.Length; i++)
            {
                var found = current.Nodes.Find(n => string.Equals(n.Name, segments[i], StringComparison.Ordinal));
                if (found is null)
                {
                    problem = $"names '{segments[i]}', which the nested Scene does not have.";
                    return false;
                }

                if (i == segments.Length - 1)
                {
                    if (found.Scene is not null)
                    {
                        problem = $"names '{segments[i]}', a nested Scene; name one of its Entities with '/'.";
                        return false;
                    }

                    target = found;
                    return true;
                }

                if (found.Scene is null)
                {
                    problem = $"goes through '{segments[i]}', which is an Entity and not a nested Scene.";
                    return false;
                }

                var inner = _context.Resolve?.Invoke(AssetPaths.Normalize(found.Scene)) ?? _context.Resolve?.Invoke(found.Scene);
                if (inner is null)
                {
                    problem = $"goes through the nested Scene '{found.Scene}', which was not found.";
                    return false;
                }

                current = inner;
            }

            problem = "names no Entity.";
            return false;
        }

        private bool TryBakeValue(string label, ComponentDescriptor descriptor, string fieldPath, SceneValue value, out FieldWrite write)
        {
            write = default;
            if (!descriptor.TryGetField(fieldPath, out var field))
            {
                Report(SceneDiagnostic.UnknownField, $"{label}: {descriptor.Name} has no settable field '{fieldPath}'.");
                return false;
            }

            if (!SceneValues.TryConvert(field, value, false, out var converted, out var error))
            {
                Report(SceneDiagnostic.InvalidValue, $"{label}: {descriptor.Name}.{fieldPath} cannot be set to {value}: {error}.");
                return false;
            }

            var payload = converted.Bits;
            switch (field.Kind)
            {
                case ComponentFieldKind.Entity when converted.Text is not null:
                    if (!_names.TryGetValue(converted.Text, out var ordinal))
                    {
                        Report(SceneDiagnostic.UnknownEntity, $"{label}: {descriptor.Name}.{fieldPath} names the Entity '{converted.Text}', which the Scene does not have.");
                        return false;
                    }

                    payload = (ulong)ordinal + 1;
                    break;
                case ComponentFieldKind.TextHandle when converted.Text is not null:
                    payload = (ulong)Intern(converted.Text) + 1;
                    break;
                case ComponentFieldKind.AssetRef when converted.Bits != 0:
                    ReferenceDependencies.Add(converted.Bits);
                    break;
            }

            write = new FieldWrite(field.Offset, field.Size, field.Kind, payload);
            return true;
        }

        private void CheckParentCycles()
        {
            for (var i = 0; i < _nodes.Count; i++)
            {
                var at = i;
                var steps = 0;
                while (at >= 0 && steps <= _nodes.Count)
                {
                    at = _nodes[at].Parent;
                    steps++;
                }

                if (at >= 0)
                {
                    Report(SceneDiagnostic.ParentCycle, $"{Describe(i, _document.Nodes[i])}: its parents lead back to itself.");
                    return;
                }
            }
        }

        private int Intern(string text)
        {
            if (!_stringIndex.TryGetValue(text, out var index))
            {
                index = _strings.Count;
                _strings.Add(text);
                _stringIndex.Add(text, index);
            }

            return index;
        }

        private string Describe(int ordinal, SceneNode node) =>
            node.Name is { Length: > 0 } name ? $"Entity '{name}'" : $"Entity #{ordinal}";

        private void Report(string code, string message) => _context.Diagnostics.Add(new SceneDiagnostic(code, _path, message));
    }
}

/// <summary>The constants of the baked Scene format.</summary>
internal static class SceneFormat
{
    /// <summary>The bytes <c>DNGS</c>, little-endian.</summary>
    public const uint Magic = 0x53474E44;

    /// <summary>The version of the format; a loader refuses another.</summary>
    public const int Version = 1;

    public const byte EntityNode = 0;

    public const byte NestedNode = 1;
}
