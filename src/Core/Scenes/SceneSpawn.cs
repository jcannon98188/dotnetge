using System;
using System.Collections.Generic;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Scenes;

/// <summary>Which side of a networked game a World's Scene spawns run on (ADR 0023: Network Ids are server-only).</summary>
[UnstableApi]
public enum SceneRole
{
    /// <summary>A single-player game or a tool: no Network Ids are involved.</summary>
    Local,

    /// <summary>A Server: it spawns Scenes and gives the Entities with replicated Components Network Ids.</summary>
    Server,

    /// <summary>A Client: it never spawns a Scene that has replicated Components; the Server spawns those and replicates them (ADR 0005).</summary>
    Client,
}

/// <summary>
/// Gives an Entity a Network Id. The networking layer implements it and sets it on <see cref="SceneSpawner.NetworkIds"/> of a Server's World; the spawn calls it once for every spawned
/// Entity that has a replicated Component, in the order the Entities were created, after the whole Scene was spawned, so the order is the same on every run.
/// </summary>
[UnstableApi]
public interface INetworkIdAssigner
{
    /// <summary>Assigns a Network Id to <paramref name="entity"/>, a live Entity of <paramref name="world"/>.</summary>
    void Assign(World world, Entity entity);
}

/// <summary>Where and how a Scene spawns.</summary>
[UnstableApi]
public sealed class SceneSpawnOptions
{
    /// <summary>The Entity the Scene instance's root hangs under; the null Entity (the default) means the root has no parent. It may be a deferred handle of the same Command Buffer.</summary>
    public Entity Parent { get; set; }

    /// <summary>Value overrides applied after the Scene and its nested Scenes' own overrides, so they win. An Entity path has <c>/</c> between the names of nested instances and the Entity; the value of an Entity field may be a live <see cref="Entity"/>.</summary>
    public List<SceneOverride> Overrides { get; } = [];
}

/// <summary>The Entities one spawn of a Scene made: its root, and every named Entity by its local name.</summary>
[UnstableApi]
public sealed class SceneInstance
{
    internal SceneInstance(Scene scene, Entity[] entities, SceneInstance?[] children, Entity root)
    {
        Scene = scene;
        Entities = entities;
        Children = children;
        Root = root;
    }

    /// <summary>The root Entity of the instance. It has <see cref="SceneRoot"/>, and destroying it destroys the whole instance.</summary>
    public Entity Root { get; }

    internal Scene Scene { get; }

    internal Entity[] Entities { get; }

    internal SceneInstance?[] Children { get; }

    /// <summary>Finds an Entity by the local name it has in the Scene; a name inside a nested Scene has the name of the nested instance and <c>/</c> before it (<c>torch/flame</c>). A nested instance's own name finds its root.</summary>
    public bool TryFind(string path, out Entity entity)
    {
        ArgumentNullException.ThrowIfNull(path);
        var current = this;
        var segments = path.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            if (!current.Scene.TryFindNode(segments[i], out var ordinal))
            {
                break;
            }

            if (i == segments.Length - 1)
            {
                entity = current.Entities[ordinal];
                return true;
            }

            if (current.Children[ordinal] is not { } child)
            {
                break;
            }

            current = child;
        }

        entity = default;
        return false;
    }
}

/// <summary>What happened to one Scene spawn: it finished, or it failed.</summary>
[UnstableApi]
public readonly struct SceneSpawnEvent
{
    internal SceneSpawnEvent(Entity root, AssetId scene, SceneInstance? instance, string message)
    {
        Root = root;
        Scene = scene;
        Instance = instance;
        Message = message;
    }

    /// <summary>The Entity the spawn returned to the Command Buffer. After a failure it is destroyed.</summary>
    public Entity Root { get; }

    /// <summary>The Scene Asset the spawn was for, or the null id when a loaded <see cref="Scene"/> was spawned directly.</summary>
    public AssetId Scene { get; }

    /// <summary>The Entities of the spawn; null when it failed.</summary>
    public SceneInstance? Instance { get; }

    /// <summary>True when the Scene spawned.</summary>
    public bool Succeeded => Instance is not null;

    /// <summary>Why the spawn failed, or an empty string.</summary>
    public string Message { get; }
}

internal sealed class SceneSpawnException : Exception
{
    public SceneSpawnException(string message)
        : base(message)
    {
    }
}
