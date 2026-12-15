using System;
using System.Collections.Generic;
using System.IO;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Scenes;

/// <summary>
/// A loaded Scene (ADR 0023): the baked Entities and Components of a Scene Asset, checked against the running game's Components, ready to spawn. A Scene holds no World
/// state, so one Scene spawns any number of times into any number of Worlds.
/// </summary>
[UnstableApi]
public sealed class Scene
{
    private readonly Dictionary<string, int> _names = new(StringComparer.Ordinal);

    private Scene(ComponentCatalog catalog, string[] strings, SceneNodeData[] nodes)
    {
        Catalog = catalog;
        Strings = strings;
        Nodes = nodes;
        var nested = new SortedSet<ulong>();
        for (var i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Name is { } name)
            {
                _names[name] = i;
            }

            if (nodes[i].Nested is not null)
            {
                nested.Add(nodes[i].NestedId);
                HasReplicatedComponents |= nodes[i].Nested!.HasReplicatedComponents;
            }

            foreach (var component in nodes[i].Components)
            {
                HasReplicatedComponents |= component.Descriptor.IsReplicated;
            }
        }

        var ids = new List<AssetId>(nested.Count);
        foreach (var id in nested)
        {
            ids.Add(new AssetId(id));
        }

        NestedScenes = ids;
    }

    /// <summary>The Components of the game the Scene was loaded against; spawn overrides name Components through it.</summary>
    public ComponentCatalog Catalog { get; }

    /// <summary>The number of nodes the Scene itself lists: its own Entities and its nested Scene instances.</summary>
    public int NodeCount => Nodes.Length;

    /// <summary>The Scene Assets the Scene nests, sorted by id.</summary>
    public IReadOnlyList<AssetId> NestedScenes { get; }

    /// <summary>True when an Entity of the Scene, or of a nested Scene, has a replicated Component (ADR 0005): a Server gives those Entities Network Ids, and a Client does not spawn the Scene.</summary>
    public bool HasReplicatedComponents { get; }

    internal string[] Strings { get; }

    internal SceneNodeData[] Nodes { get; }

    /// <summary>The ordinal of the node called <paramref name="name"/>, in authoring order.</summary>
    internal bool TryFindNode(string name, out int ordinal) => _names.TryGetValue(name, out ordinal);

    /// <summary>
    /// Loads a baked Scene. The Components it uses must exist in <paramref name="catalog"/> with the layout the Scene was baked against, or the load fails by
    /// naming the Component: a Scene is baked after the game compiled, so a Component that changed since means the Scene must be baked again.
    /// </summary>
    /// <param name="bytes">The baked Scene (<see cref="SceneBakeResult.Bytes"/>).</param>
    /// <param name="catalog">The Components of the running game.</param>
    /// <param name="nested">Finds the loaded Scene of a nested Scene's Asset Id; null when the Scene nests none.</param>
    /// <exception cref="InvalidDataException">The bytes are not a baked Scene, or a Component changed, or a nested Scene is missing.</exception>
    public static Scene Decode(byte[] bytes, ComponentCatalog catalog, Func<AssetId, Scene?>? nested = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentNullException.ThrowIfNull(catalog);
        try
        {
            return Read(new ByteReader(bytes), catalog, nested);
        }
        catch (InvalidDataException exception) when (exception.Data["scene"] is null)
        {
            throw new InvalidDataException("The baked Scene is damaged or is not a Scene: " + exception.Message, exception);
        }
    }

    private static Scene Read(ByteReader reader, ComponentCatalog catalog, Func<AssetId, Scene?>? nested)
    {
        if (reader.Remaining < 8 || reader.U32() != SceneFormat.Magic)
        {
            throw Named("The bytes are not a baked Scene.");
        }

        var version = reader.I32();
        if (version != SceneFormat.Version)
        {
            throw Named($"The baked Scene has format version {version}; this build reads version {SceneFormat.Version}. Bake the Scene again.");
        }

        var strings = new string[reader.Count(4)];
        for (var i = 0; i < strings.Length; i++)
        {
            strings[i] = reader.String();
        }

        var used = new Dictionary<ulong, ComponentDescriptor>();
        var componentCount = reader.Count(24);
        for (var i = 0; i < componentCount; i++)
        {
            var id = reader.U64();
            var name = reader.String();
            var size = reader.I32();
            var layoutHash = reader.U64();
            if (!catalog.TryGetById(id, out var descriptor))
            {
                throw Named($"The Scene uses the Component {name} (id {id:X16}), which the game does not define. Bake the Scene again after the Component was removed or renamed.");
            }

            if (descriptor.Size != size || descriptor.LayoutHash != layoutHash)
            {
                throw Named($"The Scene was baked against a different layout of the Component {name} than the game has. Bake the Scene again.");
            }

            used.Add(id, descriptor);
        }

        var nodes = new SceneNodeData[reader.Count(13)];
        for (var i = 0; i < nodes.Length; i++)
        {
            var node = new SceneNodeData();
            var nameIndex = reader.I32();
            node.Name = nameIndex < 0 ? null : StringAt(strings, nameIndex);
            node.Parent = reader.I32();
            if (node.Parent < -1 || node.Parent >= nodes.Length)
            {
                throw Named("A parent of the Scene's Entities is out of range.");
            }

            var kind = reader.U8();
            if (kind == SceneFormat.EntityNode)
            {
                var count = reader.Count(12);
                node.Components = new SceneComponentData[count];
                for (var c = 0; c < count; c++)
                {
                    var id = reader.U64();
                    if (!used.TryGetValue(id, out var descriptor))
                    {
                        throw Named($"The Scene lists the Component {id:X16} without declaring it.");
                    }

                    var writes = new FieldWrite[reader.Count(17)];
                    for (var w = 0; w < writes.Length; w++)
                    {
                        writes[w] = ReadWrite(reader, descriptor, strings.Length, nodes.Length);
                    }

                    node.Components[c] = new SceneComponentData(descriptor, writes);
                }
            }
            else if (kind == SceneFormat.NestedNode)
            {
                node.NestedId = reader.U64();
                node.NestedPath = StringAt(strings, reader.I32());
                node.Nested = nested?.Invoke(new AssetId(node.NestedId))
                    ?? throw Named($"The Scene nests '{node.NestedPath}', which is not loaded.");
                var overrides = new SceneOverrideData[reader.Count(33)];
                for (var o = 0; o < overrides.Length; o++)
                {
                    var path = StringAt(strings, reader.I32());
                    var id = reader.U64();
                    var field = StringAt(strings, reader.I32());
                    if (!used.TryGetValue(id, out var descriptor))
                    {
                        throw Named($"The Scene overrides the Component {id:X16} without declaring it.");
                    }

                    overrides[o] = new SceneOverrideData(path, descriptor, field, ReadWrite(reader, descriptor, strings.Length, nodes.Length));
                }

                node.Overrides = overrides;
            }
            else
            {
                throw Named($"The Scene has a node of the unknown kind {kind}.");
            }

            nodes[i] = node;
        }

        if (reader.Remaining != 0)
        {
            throw Named("The baked Scene has bytes after its last node.");
        }

        return new Scene(catalog, strings, nodes);
    }

    private static FieldWrite ReadWrite(ByteReader reader, ComponentDescriptor descriptor, int stringCount, int nodeCount)
    {
        var offset = reader.I32();
        var size = reader.I32();
        var kind = reader.U8();
        var payload = reader.U64();
        if (kind > (byte)ComponentFieldKind.TextHandle || size < 1 || size > 8 || offset < 0 || offset + size > descriptor.Size)
        {
            throw Named($"A field of {descriptor.Name} in the Scene does not fit the Component.");
        }

        if (((ComponentFieldKind)kind == ComponentFieldKind.Entity && payload > (ulong)nodeCount)
            || ((ComponentFieldKind)kind == ComponentFieldKind.TextHandle && payload > (ulong)stringCount))
        {
            throw Named($"A field of {descriptor.Name} in the Scene refers to something the Scene does not have.");
        }

        return new FieldWrite(offset, size, (ComponentFieldKind)kind, payload);
    }

    private static string StringAt(string[] strings, int index) =>
        (uint)index < (uint)strings.Length ? strings[index] : throw Named("A string of the baked Scene is out of range.");

    private static InvalidDataException Named(string message)
    {
        var exception = new InvalidDataException(message);
        exception.Data["scene"] = true;
        return exception;
    }
}

internal sealed class SceneComponentData
{
    public SceneComponentData(ComponentDescriptor descriptor, FieldWrite[] writes)
    {
        Descriptor = descriptor;
        Writes = writes;
    }

    public ComponentDescriptor Descriptor { get; }

    public FieldWrite[] Writes { get; }
}

internal sealed class SceneOverrideData
{
    public SceneOverrideData(string path, ComponentDescriptor component, string field, FieldWrite write)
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

internal sealed class SceneNodeData
{
    public string? Name { get; set; }

    public int Parent { get; set; } = -1;

    public SceneComponentData[] Components { get; set; } = [];

    public Scene? Nested { get; set; }

    public ulong NestedId { get; set; }

    public string NestedPath { get; set; } = string.Empty;

    public SceneOverrideData[] Overrides { get; set; } = [];
}

/// <summary>The loader of Scene Assets (kind <c>scene</c>): it decodes the baked bytes against the game's Components and takes the nested Scenes from the Asset's dependencies.</summary>
[UnstableApi]
public sealed class SceneLoader : AssetLoader<Scene>
{
    /// <summary>The Asset kind a baked Scene is stored under.</summary>
    public const string SceneKind = "scene";

    private readonly ComponentCatalog _catalog;

    /// <summary>Creates a loader for Scenes of the game whose Components are <paramref name="catalog"/>.</summary>
    public SceneLoader(ComponentCatalog catalog)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
    }

    /// <inheritdoc />
    public override string Kind => SceneKind;

    /// <inheritdoc />
    public override Scene Decode(AssetDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Scene.Decode(context.Data.ToArray(), _catalog, id => context.GetDependency<Scene>(id));
    }
}
