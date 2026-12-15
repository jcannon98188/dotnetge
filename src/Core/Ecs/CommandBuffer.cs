using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DotNetGE.Assets;
using DotNetGE.Scenes;

namespace DotNetGE.Ecs;

/// <summary>What <see cref="World.Apply"/> did with a <see cref="CommandBuffer"/>.</summary>
/// <param name="Applied">Commands that ran: they changed the World or were a legal no-op, such as removing a Component the Entity did not have.</param>
/// <param name="Skipped">Commands dropped because their target Entity was no longer alive when they ran.</param>
public readonly record struct CommandBufferResult(int Applied, int Skipped);

/// <summary>
/// A recorded list of Entity creations, destructions and Component changes, applied by the World at a safe point instead of
/// immediately (ADR 0003). Values are copied into the buffer as plain bytes when recorded. <see cref="Create"/> returns a deferred
/// handle that later commands in the same buffer can name and that <see cref="Resolve"/> maps to the real Entity after
/// <see cref="World.Apply"/>.
/// </summary>
/// <remarks>
/// A command whose target is stale when it runs (destroyed by an earlier command, or by anything since the handle was taken) is
/// skipped and counted, never applied to whichever Entity has reused the slot. A buffer applies once; <see cref="Clear"/> readies it
/// for reuse. A buffer is not thread-safe: give each System its own.
/// </remarks>
public sealed unsafe class CommandBuffer
{
    internal const byte OpCreate = 1;
    internal const byte OpDestroy = 2;
    internal const byte OpAdd = 3;
    internal const byte OpRemove = 4;
    internal const byte OpSpawn = 5;

    private readonly List<SpawnRequest> _spawns = [];
    private readonly List<ComponentDescriptor> _descriptors = [];
    private readonly Dictionary<ulong, int> _descriptorIndex = [];
    private readonly List<Entity> _created = [];
    private byte[] _data = new byte[256];
    private int _createdCount;
    private bool _applied;

    /// <summary>The number of recorded commands.</summary>
    public int Count { get; private set; }

    /// <summary>Records the creation of an Entity and returns a deferred handle for it.</summary>
    public Entity Create()
    {
        RequireRecording();
        Begin(OpCreate, 1);
        return Entity.Deferred(_createdCount++);
    }

    /// <summary>
    /// Records spawning <paramref name="scene"/> (ADR 0023) and returns a deferred handle for its root Entity, which <see cref="Resolve"/> maps to the real Entity after
    /// <see cref="World.Apply"/>. The Entities of the Scene are made when the buffer is applied, in the order the Scene lists them, so what a Scene spawns is the same on every run.
    /// A spawn that cannot complete (see <see cref="SceneSpawnEvent"/>) leaves no Entity behind and counts as skipped.
    /// </summary>
    /// <param name="scene">The loaded Scene.</param>
    /// <param name="options">Where and how it spawns; null spawns it at the top level with no overrides.</param>
    [UnstableApi]
    public Entity Spawn(Scene scene, SceneSpawnOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return RecordSpawn(new SpawnRequest(scene, default, options?.Parent ?? default, options?.Overrides.ToArray() ?? []));
    }

    /// <summary>
    /// Records spawning the Scene Asset <paramref name="scene"/>. When the Asset is not loaded yet, the spawn holds it, loads it, and completes at the start of the first Frame where it is Ready; until then the returned
    /// root is a bare Entity. The World's <see cref="SceneSpawner.Events"/> report the outcome.
    /// </summary>
    /// <param name="scene">The Scene Asset.</param>
    /// <param name="options">Where and how it spawns; null spawns it at the top level with no overrides.</param>
    [UnstableApi]
    public Entity Spawn(AssetRef<Scene> scene, SceneSpawnOptions? options = null)
    {
        return RecordSpawn(new SpawnRequest(null, scene, options?.Parent ?? default, options?.Overrides.ToArray() ?? []));
    }

    /// <summary>Records the destruction of <paramref name="entity"/>. Destroying the root of a Scene instance destroys the whole instance.</summary>
    public void Destroy(Entity entity)
    {
        RequireRecording();
        CheckTarget(entity);
        WriteHeader(OpDestroy, entity);
    }

    /// <summary>Records adding <typeparamref name="T"/> with <paramref name="value"/>, or overwriting it when the Entity has it (see <see cref="World.Add{T}(Entity, in T)"/>).</summary>
    public void Add<T>(Entity entity, in T value)
        where T : unmanaged, IComponent
    {
        RequireRecording();
        CheckTarget(entity);
        var descriptor = T.Descriptor;
        var at = WriteHeader(OpAdd, entity, descriptor.Size + 8);
        Write(at + 9, DescriptorSlot(descriptor));
        Write(at + 13, descriptor.Size);
        Unsafe.WriteUnaligned(ref _data[at + 17], value);
    }

    /// <summary>Records adding Tag <typeparamref name="T"/>.</summary>
    public void Add<T>(Entity entity)
        where T : unmanaged, IComponent
    {
        RequireRecording();
        CheckTarget(entity);
        var descriptor = T.Descriptor;
        if (!descriptor.IsTag)
        {
            throw new ArgumentException($"{descriptor.Name} has data; pass its value.", nameof(entity));
        }

        var at = WriteHeader(OpAdd, entity, 8);
        Write(at + 9, DescriptorSlot(descriptor));
        Write(at + 13, 0);
    }

    /// <summary>Records removing <typeparamref name="T"/>; removing a Component the Entity lacks is a no-op when applied.</summary>
    public void Remove<T>(Entity entity)
        where T : unmanaged, IComponent
    {
        RequireRecording();
        CheckTarget(entity);
        var at = WriteHeader(OpRemove, entity, 4);
        Write(at + 9, DescriptorSlot(T.Descriptor));
    }

    /// <summary>The real Entity a deferred handle from <see cref="Create"/> became. Valid after <see cref="World.Apply"/> until <see cref="Clear"/>.</summary>
    /// <exception cref="InvalidOperationException">The buffer has not been applied.</exception>
    /// <exception cref="ArgumentException">The handle is not a deferred handle of this buffer.</exception>
    public Entity Resolve(Entity deferred)
    {
        if (!_applied)
        {
            throw new InvalidOperationException("The buffer has not been applied yet.");
        }

        if (!deferred.IsDeferred || deferred.DeferredOrdinal >= _created.Count)
        {
            throw new ArgumentException($"{deferred} is not a deferred handle issued by this buffer.", nameof(deferred));
        }

        return _created[deferred.DeferredOrdinal];
    }

    /// <summary>Forgets every command and every deferred handle, so the buffer can record again.</summary>
    public void Clear()
    {
        Length = 0;
        Count = 0;
        _createdCount = 0;
        _created.Clear();
        _spawns.Clear();
        _applied = false;
    }

    internal int Length { get; private set; }

    internal List<SpawnRequest> Spawns => _spawns;

    internal byte[] Data => _data;

    internal List<Entity> Created => _created;

    internal ComponentDescriptor Descriptor(int slot) => _descriptors[slot];

    /// <summary>Marks every text handle in the values of the pending Add commands as reachable, so a sweep keeps a text only a not-yet-applied buffer refers to.</summary>
    internal void MarkTextHandles(TextStore store)
    {
        if (_applied)
        {
            return;
        }

        for (var at = 0; at < Length;)
        {
            switch (_data[at])
            {
                case OpCreate:
                    at += 1;
                    break;
                case OpSpawn:
                    at += 5;
                    break;
                case OpDestroy:
                    at += 9;
                    break;
                case OpRemove:
                    at += 13;
                    break;
                default:
                    var offsets = _descriptors[Read<int>(_data, at + 9)].TextHandleOffsets;
                    foreach (var offset in offsets)
                    {
                        store.Mark(Read<ulong>(_data, at + 17 + offset));
                    }

                    at += 17 + Read<int>(_data, at + 13);
                    break;
            }
        }
    }

    internal void MarkApplied()
    {
        if (_applied)
        {
            throw new InvalidOperationException("The buffer was already applied; call Clear() to reuse it.");
        }

        _applied = true;
    }

    internal static T Read<T>(byte[] data, int at)
        where T : unmanaged => Unsafe.ReadUnaligned<T>(ref data[at]);

    private Entity RecordSpawn(SpawnRequest request)
    {
        RequireRecording();
        if (!request.Parent.IsNull)
        {
            CheckTarget(request.Parent);
        }

        var at = Begin(OpSpawn, 5);
        Write(at + 1, _spawns.Count);
        _spawns.Add(request);
        return Entity.Deferred(_createdCount++);
    }

    private void RequireRecording()
    {
        if (_applied)
        {
            throw new InvalidOperationException("The buffer was already applied; call Clear() before recording again.");
        }
    }

    private void CheckTarget(Entity entity)
    {
        if (entity.IsDeferred && entity.DeferredOrdinal >= _createdCount)
        {
            throw new ArgumentException($"{entity} was not issued by this buffer.", nameof(entity));
        }
    }

    private int DescriptorSlot(ComponentDescriptor descriptor)
    {
        if (!_descriptorIndex.TryGetValue(descriptor.StableId, out var slot))
        {
            slot = _descriptors.Count;
            _descriptors.Add(descriptor);
            _descriptorIndex.Add(descriptor.StableId, slot);
        }

        return slot;
    }

    /// <summary>Reserves a command of <paramref name="bytes"/> bytes and returns its start offset.</summary>
    private int Begin(byte op, int bytes)
    {
        var at = Length;
        if (at + bytes > _data.Length)
        {
            Array.Resize(ref _data, Math.Max(_data.Length * 2, at + bytes));
        }

        Length = at + bytes;
        Count++;
        _data[at] = op;
        return at;
    }

    private int WriteHeader(byte op, Entity entity, int extra = 0)
    {
        var at = Begin(op, 9 + extra);
        Unsafe.WriteUnaligned(ref _data[at + 1], entity.Value);
        return at;
    }

    private void Write(int at, int value) => Unsafe.WriteUnaligned(ref _data[at], value);

    /// <summary>One recorded Scene spawn: a loaded Scene or a Scene Asset, where it hangs, and its overrides.</summary>
    internal sealed class SpawnRequest
    {
        public SpawnRequest(Scene? scene, AssetRef<Scene> reference, Entity parent, SceneOverride[] overrides)
        {
            Scene = scene;
            Reference = reference;
            Parent = parent;
            Overrides = overrides;
        }

        public Scene? Scene { get; }

        public AssetRef<Scene> Reference { get; }

        public Entity Parent { get; }

        public SceneOverride[] Overrides { get; }
    }
}
