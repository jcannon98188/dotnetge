using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Scenes;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Scenes.Cases;

/// <summary>A Scene baked after the C# compile spawns the expected Entities and Components, through the Command Buffer, in a headless Game (ADR 0023).</summary>
public static class SpawnCases
{
    private const string Level = """
        {
          // the hero and the hat on its head
          "entities": [
            { "name": "hero", "components": { "@Spot": { "X": 3, "Y": -4 }, "@Light": { "Intensity": 1.5, "Mode": 2, "Range": { "Min": 1, "Max": 9 } }, "@Marker": {} } },
            { "name": "hat", "parent": "hero", "components": { "@Label": { "Title": "Hat", "Icon": "textures/hat.png" }, "@Follows": { "Target": "hero" } } },
          ],
        }
        """;

    private const string Crowd = """
        {
          "entities": [
            { "name": "a", "components": { "@Spot": { "X": 1 } } },
            { "name": "b", "components": { "@Spot": { "X": 2 } } },
            { "name": "c", "parent": "b", "components": { "@Spot": { "X": 3 } } },
          ],
        }
        """;

    [Case]
    public static void A_Scene_baked_from_text_spawns_its_Entities_and_Components_in_a_headless_Game()
    {
        var project = new Project().Add("scenes/level.scene", Level);
        using var game = project.NewGame();
        var world = game.World;
        var buffer = new CommandBuffer();
        var deferred = buffer.Spawn(Harness.Ref("scenes/level.scene"));

        var result = world.Apply(buffer);
        var spawned = Harness.FramesUntilSpawned(game, world);

        Assert.Equal(1, result.Applied);
        Assert.True(spawned.Succeeded, spawned.Message);
        Assert.Equal(AssetId.FromPath("scenes/level.scene"), spawned.Scene);
        var hero = buffer.Resolve(deferred);
        Assert.Equal(hero, spawned.Root);
        Assert.Equal(2, world.EntityCount);

        Assert.True(spawned.Instance!.TryFind("hero", out var found));
        Assert.Equal(hero, found);
        var hat = Harness.Find(spawned.Instance, "hat");

        Assert.Equal(3, world.Get<Spot>(hero).X);
        Assert.Equal(-4, world.Get<Spot>(hero).Y);
        Assert.Near(1.5f, world.Get<Light>(hero).Intensity, 0f);
        Assert.Equal(Mode.Alert, world.Get<Light>(hero).Mode);
        Assert.Equal(1, world.Get<Light>(hero).Range.Min);
        Assert.Equal(9, world.Get<Light>(hero).Range.Max);
        Assert.True(world.Has<Marker>(hero));
        Assert.True(world.Has<SceneRoot>(hero), "the root of an instance is marked");
        Assert.False(world.Has<SceneRoot>(hat));

        Assert.Equal(hero, world.Get<ParentLink>(hat).Value);
        Assert.Equal(hero, world.Get<Follows>(hat).Target);
        Assert.Equal("Hat", world.Text.Get(world.Get<Label>(hat).Title).Text);
        Assert.Equal(AssetId.FromPath("textures/hat.png"), world.Get<Label>(hat).Icon.Id);
        Assert.False(world.Has<Spot>(hat));
    }

    [Case]
    public static void A_loaded_Scene_spawns_at_the_Command_Buffer_Apply_and_not_before()
    {
        var scene = new Project().Add("scenes/level.scene", Level).Load("scenes/level.scene");
        using var world = new World();
        var buffer = new CommandBuffer();

        var deferred = buffer.Spawn(scene);

        Assert.True(deferred.IsDeferred, "the buffer hands out a placeholder");
        Assert.Equal(0, world.EntityCount);

        var result = world.Apply(buffer);

        Assert.Equal(1, result.Applied);
        Assert.Equal(0, result.Skipped);
        Assert.Equal(2, world.EntityCount);
        Assert.True(world.IsAlive(buffer.Resolve(deferred)));
        Assert.True(Harness.Last(world).Succeeded);
    }

    [Case]
    public static void A_Scene_with_several_roots_spawns_under_one_root_Entity()
    {
        var scene = new Project().Add("scenes/crowd.scene", Crowd).Load("scenes/crowd.scene");
        using var world = new World();

        var root = Harness.Spawn(world, scene);

        Assert.Equal(4, world.EntityCount);
        Assert.True(world.Has<SceneRoot>(root));
        Assert.False(world.Has<Spot>(root), "the made-up root carries no authored Component");
        var instance = Harness.Last(world).Instance!;
        var a = Harness.Find(instance, "a");
        var b = Harness.Find(instance, "b");
        var c = Harness.Find(instance, "c");
        Assert.Equal(root, world.Get<ParentLink>(a).Value);
        Assert.Equal(root, world.Get<ParentLink>(b).Value);
        Assert.Equal(b, world.Get<ParentLink>(c).Value);
        Assert.Equal(2, world.Get<Spot>(b).X);
    }

    [Case]
    public static void Spawning_a_Scene_twice_makes_two_independent_instances()
    {
        var scene = new Project().Add("scenes/level.scene", Level).Load("scenes/level.scene");
        using var world = new World();

        var first = Harness.Spawn(world, scene);
        var firstInstance = Harness.Last(world).Instance!;
        var second = Harness.Spawn(world, scene);
        var secondInstance = Harness.Last(world).Instance!;
        world.Get<Spot>(first).X = 99;

        Assert.Equal(4, world.EntityCount);
        Assert.NotEqual(first, second);
        Assert.Equal(3, world.Get<Spot>(second).X);
        Assert.Equal(second, world.Get<Follows>(Harness.Find(secondInstance, "hat")).Target);
        Assert.Equal(first, world.Get<Follows>(Harness.Find(firstInstance, "hat")).Target);
    }

    [Case]
    public static void A_Scene_spawned_with_a_Parent_hangs_its_root_under_it()
    {
        var scene = new Project().Add("scenes/level.scene", Level).Load("scenes/level.scene");
        using var world = new World();
        var buffer = new CommandBuffer();
        var holder = buffer.Create();
        var options = new SceneSpawnOptions { Parent = holder };
        var deferred = buffer.Spawn(scene, options);

        world.Apply(buffer);

        var root = buffer.Resolve(deferred);
        Assert.Equal(buffer.Resolve(holder), world.Get<ParentLink>(root).Value);
        Assert.True(Harness.Last(world).Succeeded);
    }

    [Case]
    public static void A_spawn_under_a_dead_Parent_fails_and_leaves_nothing_behind()
    {
        var scene = new Project().Add("scenes/level.scene", Level).Load("scenes/level.scene");
        using var world = new World();
        var parent = world.Create();
        world.Destroy(parent);

        var buffer = new CommandBuffer();
        buffer.Spawn(scene, new SceneSpawnOptions { Parent = parent });
        world.Apply(buffer);

        var spawned = Harness.Last(world);
        Assert.False(spawned.Succeeded);
        Assert.True(spawned.Message.Length > 0, "a failed spawn says why");
        Assert.Equal(0, world.EntityCount);
    }

    [Case]
    public static void Destroying_the_root_of_an_instance_destroys_the_whole_instance()
    {
        var scene = new Project().Add("scenes/crowd.scene", Crowd).Load("scenes/crowd.scene");
        using var world = new World();
        var bystander = world.Create();
        var root = Harness.Spawn(world, scene);
        var c = Harness.Find(Harness.Last(world).Instance!, "c");

        world.Destroy(root);

        Assert.Equal(1, world.EntityCount);
        Assert.False(world.IsAlive(c));
        Assert.True(world.IsAlive(bystander));
    }

    [Case]
    public static void A_Scene_Asset_that_is_still_loading_spawns_when_it_is_Ready()
    {
        var project = new Project().Add("scenes/level.scene", Level);
        using var game = project.NewGame(latencyPolls: 5);
        var world = game.World;
        var buffer = new CommandBuffer();
        buffer.Spawn(Harness.Ref("scenes/level.scene"));

        world.Apply(buffer);

        Assert.Equal(1, world.Scenes.PendingCount);
        Assert.Equal(0, world.Scenes.Events.Count);
        Assert.Equal(1, world.EntityCount);

        var spawned = Harness.FramesUntilSpawned(game, world);

        Assert.True(spawned.Succeeded, spawned.Message);
        Assert.Equal(0, world.Scenes.PendingCount);
        Assert.Equal(2, world.EntityCount);
    }

    [Case]
    public static void A_Scene_Asset_that_does_not_exist_fails_the_spawn_and_removes_the_root()
    {
        var project = new Project().Add("scenes/level.scene", Level);
        using var game = project.NewGame();
        var world = game.World;
        var buffer = new CommandBuffer();
        var deferred = buffer.Spawn(Harness.Ref("scenes/nowhere.scene"));

        world.Apply(buffer);
        var spawned = Harness.FramesUntilSpawned(game, world);

        Assert.False(spawned.Succeeded);
        Assert.True(spawned.Message.Length > 0, "a failed spawn says why");
        Assert.Equal(0, world.Scenes.PendingCount);
        Assert.False(world.IsAlive(buffer.Resolve(deferred)));
        Assert.Equal(0, world.EntityCount);
    }

    [Case]
    public static void A_Game_without_Components_cannot_spawn_a_Scene_Asset()
    {
        using var world = new World();
        var buffer = new CommandBuffer();
        buffer.Spawn(Harness.Ref("scenes/level.scene"));

        world.Apply(buffer);

        var spawned = Harness.Last(world);
        Assert.False(spawned.Succeeded);
        Assert.Equal(0, world.EntityCount);
    }

    [Case]
    public static void A_Scene_Asset_spawns_again_after_it_was_unloaded()
    {
        var project = new Project().Add("scenes/level.scene", Level);
        using var game = project.NewGame();
        var world = game.World;
        for (var round = 0; round < 2; round++)
        {
            var buffer = new CommandBuffer();
            buffer.Spawn(Harness.Ref("scenes/level.scene"));
            world.Apply(buffer);
            Harness.FramesUntilNothingPends(game, world);

            // The Asset may still be loaded from the first round, so the spawn can finish inside Apply, before the Frame that clears the events.
            Assert.Equal(2 * (round + 1), world.EntityCount);
        }

        Assert.Equal(0, world.Scenes.PendingCount);
    }
}
