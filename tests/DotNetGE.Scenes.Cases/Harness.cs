using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Scenes;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Scenes.Cases;

/// <summary>An importer that passes the baked Scene through: the Scene bake happens before the content bake, and the Scene loader reads what the bake wrote.</summary>
internal sealed class PassThroughImporter : IAssetImporter
{
    public PassThroughImporter(string kind)
    {
        Kind = kind;
    }

    public string Kind { get; }

    public int Version => 1;

    public byte[] Import(ImportContext context) => context.Source;
}

/// <summary>A small Scene project: Scene texts by path, baked together against the Components of this assembly.</summary>
internal sealed class Project
{
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SceneDocument> _documents = new(StringComparer.Ordinal);

    /// <summary>The Component names in the texts are written as <c>@Spot</c>, which stands for the full C# name.</summary>
    public const string Namespace = "DotNetGE.Scenes.Cases.";

    public static ComponentCatalog Catalog { get; } = new(GeneratedComponents.All);

    public static string Expand(string text) => text.Replace("@", Namespace, StringComparison.Ordinal);

    public Project Add(string path, string text)
    {
        _texts[path] = Expand(text);
        return this;
    }

    public SceneDocument? Resolve(string path)
    {
        if (_documents.TryGetValue(path, out var cached))
        {
            return cached;
        }

        if (!_texts.TryGetValue(path, out var text))
        {
            return null;
        }

        var diagnostics = new List<SceneDiagnostic>();
        SceneText.TryParse(path, text, out var document, diagnostics);
        _documents[path] = document;
        return document;
    }

    /// <summary>Bakes the Scene at <paramref name="path"/> and fails the Case when it does not bake.</summary>
    public SceneBakeResult Bake(string path)
    {
        var result = SceneBaker.Bake(path, _texts[path], Catalog, Resolve);
        Assert.True(result.Succeeded, string.Join("; ", result.Diagnostics));
        return result;
    }

    /// <summary>Bakes the Scene at <paramref name="path"/>, whatever the outcome.</summary>
    public SceneBakeResult TryBake(string path) => SceneBaker.Bake(path, _texts[path], Catalog, Resolve);

    /// <summary>Bakes and decodes the Scene at <paramref name="path"/>, with its nested Scenes.</summary>
    public Scene Load(string path)
    {
        var cache = new Dictionary<ulong, Scene>();
        return Load(path, cache);
    }

    private Scene Load(string path, Dictionary<ulong, Scene> cache)
    {
        var baked = Bake(path);
        foreach (var id in baked.DataDependencies)
        {
            if (!cache.ContainsKey(id.Value))
            {
                foreach (var candidate in _texts.Keys)
                {
                    if (AssetId.FromPath(candidate) == id)
                    {
                        cache[id.Value] = Load(candidate, cache);
                    }
                }
            }
        }

        return Scene.Decode(baked.Bytes, Catalog, id => cache.TryGetValue(id.Value, out var scene) ? scene : null);
    }

    /// <summary>The Content Pack of every Scene of the project, baked by the content baker.</summary>
    public BakeResult Pack()
    {
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0" };
        request.Importers.Add(new PassThroughImporter(SceneLoader.SceneKind));
        foreach (var path in _texts.Keys)
        {
            var baked = Bake(path);
            var dependencies = new List<string>();
            foreach (var id in baked.DataDependencies)
            {
                foreach (var candidate in _texts.Keys)
                {
                    if (AssetId.FromPath(candidate) == id)
                    {
                        dependencies.Add(candidate);
                    }
                }
            }

            request.Sources.Add(new ContentSource(path, baked.Bytes, SceneLoader.SceneKind, dependencies));
        }

        return ContentBaker.Bake(request);
    }

    /// <summary>A headless Game over the Content Pack of the project, with the game's Components.</summary>
    public Game NewGame(int latencyPolls = 0)
    {
        var baked = Pack();
        var area = new MemoryContentArea(latencyPolls);
        foreach (var file in baked.Files)
        {
            area.Add(file.Key, file.Value);
        }

        return new Game(Array.Empty<SystemDescriptor>(), new GameOptions { ContentArea = area, Components = GeneratedComponents.All });
    }
}

internal static class Harness
{
    public const int MaxFrames = 100;

    /// <summary>The time of the last Frame of each Game, because a Frame Request never goes back in time.</summary>
    private static readonly ConditionalWeakTable<Game, StrongBox<int>> Clocks = new();

    public static FrameRequest FrameAt(int milliseconds) => new(TimeSpan.FromMilliseconds(milliseconds), new SurfaceDescription(640, 360));

    public static AssetRef<Scene> Ref(string path) => new(AssetId.FromPath(path));

    /// <summary>Spawns <paramref name="scene"/> into <paramref name="world"/> through a Command Buffer and returns the root the buffer resolved.</summary>
    public static Entity Spawn(World world, Scene scene, SceneSpawnOptions? options = null)
    {
        var buffer = new CommandBuffer();
        var deferred = buffer.Spawn(scene, options);
        var result = world.Apply(buffer);
        Assert.Equal(1, result.Applied);
        return buffer.Resolve(deferred);
    }

    /// <summary>The last spawn event of the World, which must exist.</summary>
    public static SceneSpawnEvent Last(World world)
    {
        var events = world.Scenes.Events;
        Assert.True(events.Count > 0, "the World published no Scene spawn event");
        return events[events.Count - 1];
    }

    /// <summary>Runs Frames until the World publishes a spawn event; fails when none comes.</summary>
    public static SceneSpawnEvent FramesUntilSpawned(Game game, World world)
    {
        var clock = Clocks.GetOrCreateValue(game);
        for (var frame = 0; frame < MaxFrames; frame++)
        {
            clock.Value += 16;
            game.Frame(FrameAt(clock.Value), InputBatch.Empty);
            if (world.Scenes.Events.Count > 0)
            {
                return world.Scenes.Events[0];
            }
        }

        throw new InvalidOperationException("the Scene did not spawn in " + MaxFrames + " Frames");
    }

    /// <summary>Runs Frames until no spawn of the World waits for its Scene Asset.</summary>
    public static void FramesUntilNothingPends(Game game, World world)
    {
        var clock = Clocks.GetOrCreateValue(game);
        for (var frame = 0; frame < MaxFrames && world.Scenes.PendingCount > 0; frame++)
        {
            clock.Value += 16;
            game.Frame(FrameAt(clock.Value), InputBatch.Empty);
        }

        Assert.Equal(0, world.Scenes.PendingCount);
    }

    public static Entity Find(SceneInstance instance, string path)
    {
        Assert.True(instance.TryFind(path, out var entity), "the instance has no Entity '" + path + "'");
        return entity;
    }

    /// <summary>The first diagnostic of a bake that must have failed.</summary>
    public static SceneDiagnostic FirstDiagnostic(SceneBakeResult result)
    {
        Assert.False(result.Succeeded, "the bake was expected to fail");
        Assert.True(result.Diagnostics.Count > 0, "a failed bake names what is wrong");
        return result.Diagnostics[0];
    }
}

/// <summary>A Network Id assigner that remembers which Entities it was asked to number, in order.</summary>
internal sealed class CountingAssigner : INetworkIdAssigner
{
    public List<Entity> Assigned { get; } = [];

    public void Assign(World world, Entity entity) => Assigned.Add(entity);
}
