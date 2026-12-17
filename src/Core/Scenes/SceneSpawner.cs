using DotNetGE.Hosting;
using System;
using System.Collections.Generic;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Scenes;

/// <summary>
/// The Scene spawning of one World (ADR 0023): it runs the spawns a Command Buffer recorded when the buffer is applied, keeps the spawns that wait for a Scene Asset to load, and
/// publishes how each spawn went. Reach it through <see cref="World.Scenes"/>.
/// </summary>
[UnstableApi]
public sealed class SceneSpawner
{
    private readonly World _world;
    private readonly List<SceneSpawnEvent> _events = [];
    private readonly List<Pending> _pending = [];

    internal SceneSpawner(World world)
    {
        _world = world;
    }

    /// <summary>Which side of a networked game the World is; the default is <see cref="SceneRole.Local"/>.</summary>
    public SceneRole Role { get; set; }

    /// <summary>The networking layer's Network Id assigner, called on a <see cref="SceneRole.Server"/> World only; null means Entities get no Network Ids.</summary>
    public INetworkIdAssigner? NetworkIds { get; set; }

    /// <summary>The spawns that finished or failed since the start of the last Frame (the Game clears them as a Frame begins).</summary>
    public IReadOnlyList<SceneSpawnEvent> Events => _events;

    /// <summary>The number of spawns waiting for their Scene Asset to load.</summary>
    public int PendingCount => _pending.Count;

    internal SceneService? Host { get; set; }

    internal void BeginFrame() => _events.Clear();

    /// <summary>Runs one recorded spawn into the already reserved <paramref name="root"/>; returns false when the spawn failed (the root is destroyed then).</summary>
    internal bool Spawn(CommandBuffer.SpawnRequest request, CommandBuffer buffer, Entity root)
    {
        var parent = request.Parent;
        if (parent.IsDeferred)
        {
            parent = buffer.Created[parent.DeferredOrdinal];
        }

        if (request.Scene is { } scene)
        {
            return Complete(scene, default, root, parent, request.Overrides);
        }

        var host = Host;
        if (host is null)
        {
            return Fail(root, request.Reference.Id, "The World has no Scene Service: create the Game with a Content Area and Components to spawn Scene Assets.");
        }

        var assets = host.Assets;
        if (assets.TryGet(request.Reference, out var loaded) && loaded is not null)
        {
            return Complete(loaded, request.Reference.Id, root, parent, request.Overrides);
        }

        var status = assets.GetStatus(request.Reference);
        if (status.State == AssetState.Failed)
        {
            return Fail(root, request.Reference.Id, "The Scene Asset " + request.Reference.Id + " failed to load: " + status.Message);
        }

        assets.Load(request.Reference);
        _pending.Add(new Pending(root, request.Reference, parent, request.Overrides));
        return true;
    }

    /// <summary>Finishes the pending spawns whose Scene Asset is Ready, and fails those whose Asset failed. Called once per Frame, after the Asset Service pumped.</summary>
    internal void CompletePending(SceneService host)
    {
        for (var i = 0; i < _pending.Count;)
        {
            var pending = _pending[i];
            var status = host.Assets.GetStatus(pending.Reference);
            if (!_world.IsAlive(pending.Root))
            {
                host.Assets.Unload(pending.Reference);
                _pending.RemoveAt(i);
            }
            else if (host.Assets.TryGet(pending.Reference, out var scene) && scene is not null)
            {
                _pending.RemoveAt(i);
                Complete(scene, pending.Reference.Id, pending.Root, pending.Parent, pending.Overrides);
                host.Assets.Unload(pending.Reference);
            }
            else if (status.State == AssetState.Failed)
            {
                _pending.RemoveAt(i);
                Fail(pending.Root, pending.Reference.Id, "The Scene Asset " + pending.Reference.Id + " failed to load: " + status.Message);
                host.Assets.Unload(pending.Reference);
            }
            else
            {
                i++;
            }
        }
    }

    private bool Complete(Scene scene, AssetId id, Entity root, Entity parent, SceneOverride[] overrides)
    {
        if (!parent.IsNull && !_world.IsAlive(parent))
        {
            return Fail(root, id, "The parent Entity of the Scene is not alive.");
        }

        var instantiator = new SceneInstantiator(_world, this);
        try
        {
            var instance = instantiator.Instantiate(scene, root, parent, overrides);
            _events.Add(new SceneSpawnEvent(root, id, instance, string.Empty));
            return true;
        }
        catch (SceneSpawnException exception)
        {
            instantiator.Undo();
            return Fail(root, id, exception.Message);
        }
    }

    private bool Fail(Entity root, AssetId id, string message)
    {
        if (_world.IsAlive(root))
        {
            _world.Destroy(root);
        }

        _events.Add(new SceneSpawnEvent(root, id, null, message));
        return false;
    }

    private readonly struct Pending
    {
        public Pending(Entity root, AssetRef<Scene> reference, Entity parent, SceneOverride[] overrides)
        {
            Root = root;
            Reference = reference;
            Parent = parent;
            Overrides = overrides;
        }

        public Entity Root { get; }

        public AssetRef<Scene> Reference { get; }

        public Entity Parent { get; }

        public SceneOverride[] Overrides { get; }
    }
}

/// <summary>
/// The Scene facility of a <see cref="DotNetGE.Hosting.Game"/> that has a Content Area and Components (ADR 0017, ADR 0023): it registers the loader of Scene Assets and finishes the spawns that were waiting for one.
/// It is also in the Game's Services.
/// </summary>
[UnstableApi]
[Service]
public sealed class SceneService
{
    /// <summary>Creates the service over <paramref name="assets"/> and registers the Scene loader there.</summary>
    /// <param name="assets">The Game's Asset Service.</param>
    /// <param name="catalog">The Components of the game.</param>
    public SceneService(AssetService assets, ComponentCatalog catalog)
    {
        Assets = assets ?? throw new ArgumentNullException(nameof(assets));
        Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        assets.RegisterLoader(new SceneLoader(catalog));
    }

    /// <summary>The Asset Service Scene Assets load through.</summary>
    public AssetService Assets { get; }

    /// <summary>The Components of the game.</summary>
    public ComponentCatalog Catalog { get; private set; }

    /// <summary>Replaces the catalog and the Scene loader after a Reload swapped the Game Module (ADR 0004). Scenes already loaded keep the catalog they were decoded with.</summary>
    internal void ReplaceCatalog(ComponentCatalog catalog)
    {
        Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        Assets.ReplaceLoader(new SceneLoader(catalog));
    }

    /// <summary>The loaded Scene of <paramref name="reference"/>, when it is Ready.</summary>
    public bool TryGet(AssetRef<Scene> reference, out Scene scene)
    {
        if (Assets.TryGet(reference, out var loaded) && loaded is not null)
        {
            scene = loaded;
            return true;
        }

        scene = null!;
        return false;
    }

    /// <summary>Finishes the pending spawns of <paramref name="worlds"/>. The Game calls it after the Asset Service pumped.</summary>
    internal void Pump(IReadOnlyList<World> worlds)
    {
        foreach (var world in worlds)
        {
            world.SceneSpawnerIfCreated?.CompletePending(this);
        }
    }
}

/// <summary>Spawns one Scene into one World. It remembers what it created, so a spawn that fails halfway leaves nothing behind.</summary>
internal sealed unsafe class SceneInstantiator
{
    private readonly World _world;
    private readonly SceneSpawner _spawner;
    private readonly List<Entity> _created = [];
    private readonly Dictionary<string, TextHandle> _texts = new(StringComparer.Ordinal);
    private byte[] _zero = new byte[64];

    public SceneInstantiator(World world, SceneSpawner spawner)
    {
        _world = world;
        _spawner = spawner;
    }

    public SceneInstance Instantiate(Scene scene, Entity reservedRoot, Entity parent, SceneOverride[] overrides)
    {
        if (_spawner.Role == SceneRole.Client && scene.HasReplicatedComponents)
        {
            throw new SceneSpawnException("A Client does not spawn a Scene that has replicated Components: the Server spawns it and replicates its Entities.");
        }

        _created.Add(reservedRoot);
        var instance = Build(scene, reservedRoot);
        foreach (var item in overrides)
        {
            ApplySpawnOverride(instance, item);
        }

        if (!parent.IsNull)
        {
            _world.Add(instance.Root, new ParentLink { Value = parent });
        }

        if (_spawner.Role == SceneRole.Server && _spawner.NetworkIds is { } ids)
        {
            foreach (var entity in _created)
            {
                if (_world.IsAlive(entity) && _world.HasReplicatedComponent(entity))
                {
                    ids.Assign(_world, entity);
                }
            }
        }

        return instance;
    }

    /// <summary>Destroys what the failed spawn created, except the reserved root, which the caller destroys.</summary>
    public void Undo()
    {
        for (var i = _created.Count - 1; i >= 1; i--)
        {
            if (_world.IsAlive(_created[i]))
            {
                _world.Destroy(_created[i]);
            }
        }
    }

    private SceneInstance Build(Scene scene, Entity? reserved)
    {
        var nodes = scene.Nodes;
        var entities = new Entity[nodes.Length];
        var children = new SceneInstance?[nodes.Length];
        var single = -1;
        var rootCount = 0;
        for (var i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Parent < 0)
            {
                rootCount++;
                single = i;
            }
        }

        if (rootCount != 1)
        {
            single = -1;
        }

        var implicitRoot = default(Entity);
        if (single < 0)
        {
            implicitRoot = reserved ?? NewEntity();
        }

        for (var i = 0; i < nodes.Length; i++)
        {
            var use = i == single ? reserved : null;
            var node = nodes[i];
            if (node.Nested is null)
            {
                var entity = use ?? NewEntity();
                foreach (var component in node.Components)
                {
                    AddZeroed(entity, component.Descriptor);
                }

                entities[i] = entity;
            }
            else
            {
                var child = Build(node.Nested, use);
                children[i] = child;
                entities[i] = child.Root;
            }
        }

        var root = single >= 0 ? entities[single] : implicitRoot;
        _world.AddRaw(root, SceneRoot.Descriptor, null);
        var instance = new SceneInstance(scene, entities, children, root);

        for (var i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Parent >= 0)
            {
                _world.Add(entities[i], new ParentLink { Value = entities[nodes[i].Parent] });
            }
            else if (single < 0)
            {
                _world.Add(entities[i], new ParentLink { Value = implicitRoot });
            }
        }

        for (var i = 0; i < nodes.Length; i++)
        {
            foreach (var component in nodes[i].Components)
            {
                if (component.Writes.Length == 0)
                {
                    continue;
                }

                var cell = _world.TryGetRaw(entities[i], component.Descriptor);
                foreach (var write in component.Writes)
                {
                    Write(cell, write, instance);
                }
            }
        }

        for (var i = 0; i < nodes.Length; i++)
        {
            foreach (var item in nodes[i].Overrides)
            {
                var child = children[i]!;
                if (!child.TryFind(item.Path, out var target))
                {
                    throw new SceneSpawnException($"The override of '{item.Path}' in the Scene names an Entity the nested Scene '{nodes[i].NestedPath}' does not have.");
                }

                var cell = _world.TryGetRaw(target, item.Component);
                if (cell == null)
                {
                    throw new SceneSpawnException($"The override of '{item.Path}' sets {item.Component.Name}.{item.Field}, but the Entity has no {item.Component.Name}.");
                }

                Write(cell, item.Write, instance);
            }
        }

        return instance;
    }

    private void ApplySpawnOverride(SceneInstance instance, SceneOverride item)
    {
        var where = $"The spawn override of '{item.Entity}' {item.Component}.{item.Field}";
        if (!instance.TryFind(item.Entity, out var target))
        {
            throw new SceneSpawnException($"{where} names an Entity the Scene does not have.");
        }

        if (!instance.Scene.Catalog.TryGetByName(item.Component, out var descriptor))
        {
            throw new SceneSpawnException($"{where} names the Component type '{item.Component}', which does not exist in the game.");
        }

        if (!descriptor.TryGetField(item.Field, out var field))
        {
            throw new SceneSpawnException($"{where}: {descriptor.Name} has no settable field '{item.Field}'.");
        }

        if (!SceneValues.TryConvert(field, item.Value, true, out var converted, out var error))
        {
            throw new SceneSpawnException($"{where} cannot be set to {item.Value}: {error}.");
        }

        var bits = converted.Bits;
        if (converted.Text is { } text)
        {
            if (field.Kind == ComponentFieldKind.TextHandle)
            {
                bits = TextOf(text).Value;
            }
            else if (instance.Scene.TryFindNode(text, out var ordinal))
            {
                bits = instance.Entities[ordinal].Value;
            }
            else
            {
                throw new SceneSpawnException($"{where} names the Entity '{text}', which the Scene does not have.");
            }
        }

        var cell = _world.TryGetRaw(target, descriptor);
        if (cell == null)
        {
            throw new SceneSpawnException($"{where}: the Entity has no {descriptor.Name}.");
        }

        SceneValues.WriteBits(cell + field.Offset, field.Size, bits);
    }

    private void Write(byte* cell, FieldWrite write, SceneInstance owner)
    {
        var bits = write.Payload;
        switch (write.Kind)
        {
            case ComponentFieldKind.Entity:
                bits = write.Payload == 0 ? 0 : owner.Entities[(int)write.Payload - 1].Value;
                break;
            case ComponentFieldKind.TextHandle:
                bits = write.Payload == 0 ? 0 : TextOf(owner.Scene.Strings[(int)write.Payload - 1]).Value;
                break;
        }

        SceneValues.WriteBits(cell + write.Offset, write.Size, bits);
    }

    private TextHandle TextOf(string text)
    {
        if (!_texts.TryGetValue(text, out var handle))
        {
            handle = _world.Text.Create(text);
            _texts.Add(text, handle);
        }

        return handle;
    }

    private Entity NewEntity()
    {
        var entity = _world.Create();
        _created.Add(entity);
        return entity;
    }

    private void AddZeroed(Entity entity, ComponentDescriptor descriptor)
    {
        if (descriptor.IsTag)
        {
            _world.AddRaw(entity, descriptor, null);
            return;
        }

        if (_zero.Length < descriptor.Size)
        {
            _zero = new byte[descriptor.Size];
        }

        fixed (byte* zero = _zero)
        {
            _world.AddRaw(entity, descriptor, zero);
        }
    }
}
