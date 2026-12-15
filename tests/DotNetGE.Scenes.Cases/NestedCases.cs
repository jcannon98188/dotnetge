using DotNetGE.Ecs;
using DotNetGE.Scenes;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Scenes.Cases;

/// <summary>Scenes that instance other Scenes, and the overrides of values inside an instance (ADR 0023): the outer override wins, and a Spawn's overrides come last.</summary>
public static class NestedCases
{
    private const string Torch = """
        {
          "entities": [
            { "name": "stick", "components": { "@Spot": { "X": 10, "Y": 0 } } },
            { "name": "flame", "parent": "stick", "components": { "@Spot": { "X": 0, "Y": 1 }, "@Light": { "Intensity": 1, "Range": { "Min": 0, "Max": 5 } } } },
          ],
        }
        """;

    private const string Room = """
        {
          "entities": [
            { "name": "floor", "components": { "@Spot": { "X": 0, "Y": 0 } } },
            {
              "name": "torch", "parent": "floor", "scene": "scenes/torch.scene",
              "overrides": [
                { "entity": "flame", "component": "@Light", "field": "Intensity", "value": 2.5 },
                { "entity": "stick", "component": "@Spot", "field": "X", "value": 42 },
              ],
            },
            { "name": "spare", "parent": "floor", "scene": "scenes/torch.scene" },
          ],
        }
        """;

    private const string Keep = """
        {
          "entities": [
            { "name": "wall", "components": { "@Spot": { "X": 7, "Y": 7 } } },
            {
              "name": "room", "parent": "wall", "scene": "scenes/room.scene",
              "overrides": [
                { "entity": "torch/flame", "component": "@Light", "field": "Intensity", "value": 7 },
                { "entity": "spare/flame", "component": "@Light", "field": "Range.Max", "value": 50 },
              ],
            },
          ],
        }
        """;

    private const string Hat = """
        {
          "entities": [
            { "name": "head", "components": { "@Spot": { "X": 1 } } },
            { "name": "hat", "parent": "head", "components": { "@Follows": { "Target": "head" }, "@Spot": { "X": 5 } } },
          ],
        }
        """;

    private static Project Rooms() => new Project().Add("scenes/torch.scene", Torch).Add("scenes/room.scene", Room).Add("scenes/keep.scene", Keep);

    [Case]
    public static void A_nested_Scene_spawns_its_Entities_as_an_instance_inside_the_outer_Scene()
    {
        using var world = new World();
        var scene = Rooms().Load("scenes/room.scene");

        var floor = Harness.Spawn(world, scene);

        var instance = Harness.Last(world).Instance!;
        Assert.Equal(5, world.EntityCount);
        var torch = Harness.Find(instance, "torch");
        var flame = Harness.Find(instance, "torch/flame");
        var spareFlame = Harness.Find(instance, "spare/flame");
        Assert.Equal(floor, Harness.Find(instance, "floor"));
        Assert.Equal(floor, world.Get<ParentLink>(torch).Value);
        Assert.Equal(torch, world.Get<ParentLink>(flame).Value);
        Assert.NotEqual(flame, spareFlame);
        Assert.False(instance.TryFind("torch/nothing", out _));
        Assert.False(instance.TryFind("nothing/flame", out _));
    }

    [Case]
    public static void An_override_changes_a_value_inside_one_instance_and_leaves_the_others()
    {
        using var world = new World();
        var scene = Rooms().Load("scenes/room.scene");

        Harness.Spawn(world, scene);

        var instance = Harness.Last(world).Instance!;
        Assert.Equal(42, world.Get<Spot>(Harness.Find(instance, "torch")).X);
        Assert.Near(2.5f, world.Get<Light>(Harness.Find(instance, "torch/flame")).Intensity, 0f);
        Assert.Equal(10, world.Get<Spot>(Harness.Find(instance, "spare")).X);
        Assert.Near(1f, world.Get<Light>(Harness.Find(instance, "spare/flame")).Intensity, 0f);
        Assert.Equal(5, world.Get<Light>(Harness.Find(instance, "torch/flame")).Range.Max);
    }

    [Case]
    public static void An_override_reaches_through_several_levels_of_nesting_and_the_outer_one_wins()
    {
        using var world = new World();
        var scene = Rooms().Load("scenes/keep.scene");

        var wall = Harness.Spawn(world, scene);

        var instance = Harness.Last(world).Instance!;
        Assert.Equal(6, world.EntityCount);
        Assert.Equal(wall, Harness.Find(instance, "wall"));
        Assert.Near(7f, world.Get<Light>(Harness.Find(instance, "room/torch/flame")).Intensity, 0f);
        Assert.Equal(50, world.Get<Light>(Harness.Find(instance, "room/spare/flame")).Range.Max);
        Assert.Near(1f, world.Get<Light>(Harness.Find(instance, "room/spare/flame")).Intensity, 0f);
        Assert.Equal(42, world.Get<Spot>(Harness.Find(instance, "room/torch/stick")).X);
        Assert.Equal(10, world.Get<Spot>(Harness.Find(instance, "room/spare/stick")).X);
    }

    [Case]
    public static void A_Spawn_overrides_a_value_after_the_Scene_and_may_name_a_live_Entity()
    {
        using var world = new World();
        var scene = Rooms().Add("scenes/hat.scene", Hat).Load("scenes/hat.scene");
        var other = world.Create();
        var options = new SceneSpawnOptions();
        options.Overrides.Add(new SceneOverride("hat", Project.Namespace + "Follows", "Target", other));
        options.Overrides.Add(new SceneOverride("hat", Project.Namespace + "Spot", "X", 6));

        var head = Harness.Spawn(world, scene, options);

        var hat = Harness.Find(Harness.Last(world).Instance!, "hat");
        Assert.Equal(other, world.Get<Follows>(hat).Target);
        Assert.Equal(6, world.Get<Spot>(hat).X);
        Assert.Equal(head, world.Get<ParentLink>(hat).Value);
    }

    [Case]
    public static void A_Spawn_override_that_names_a_missing_Entity_fails_the_spawn_and_leaves_nothing_behind()
    {
        using var world = new World();
        var scene = Rooms().Load("scenes/room.scene");
        var options = new SceneSpawnOptions();
        options.Overrides.Add(new SceneOverride("torch/missing", Project.Namespace + "Spot", "X", 1));

        var buffer = new CommandBuffer();
        buffer.Spawn(scene, options);
        world.Apply(buffer);

        var spawned = Harness.Last(world);
        Assert.False(spawned.Succeeded);
        Assert.True(spawned.Message.Contains("torch/missing"), "the message names the path: " + spawned.Message);
        Assert.Equal(0, world.EntityCount);
    }

    [Case]
    public static void A_nested_Scene_Asset_loads_before_its_outer_Scene_in_a_headless_Game()
    {
        using var game = Rooms().NewGame();
        var world = game.World;
        var buffer = new CommandBuffer();
        buffer.Spawn(Harness.Ref("scenes/keep.scene"));

        world.Apply(buffer);
        var spawned = Harness.FramesUntilSpawned(game, world);

        Assert.True(spawned.Succeeded, spawned.Message);
        Assert.Equal(6, world.EntityCount);
        Assert.Near(7f, world.Get<Light>(Harness.Find(spawned.Instance!, "room/torch/flame")).Intensity, 0f);
    }

    [Case]
    public static void A_nested_Scene_is_a_data_dependency_of_the_Scene_that_instances_it()
    {
        var baked = Rooms().Bake("scenes/keep.scene");

        Assert.Equal(1, baked.DataDependencies.Count);
        Assert.Equal(DotNetGE.Assets.AssetId.FromPath("scenes/room.scene"), baked.DataDependencies[0]);
    }
}
