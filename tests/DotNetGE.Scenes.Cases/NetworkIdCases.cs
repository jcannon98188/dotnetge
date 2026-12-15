using DotNetGE.Ecs;
using DotNetGE.Scenes;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Scenes.Cases;

/// <summary>Network Ids are server-only (ADR 0023, ADR 0005): a Server's spawn numbers the Entities with replicated Components, and a Client never spawns such a Scene.</summary>
public static class NetworkIdCases
{
    private const string Squad = """
        {
          "entities": [
            { "name": "leader", "components": { "@Networked": { "Team": 1 }, "@Spot": { "X": 1 } } },
            { "name": "scout", "parent": "leader", "components": { "@Networked": { "Team": 1 } } },
            { "name": "banner", "parent": "leader", "components": { "@Spot": { "X": 2 } } },
          ],
        }
        """;

    private const string Scenery = """
        {
          "entities": [
            { "name": "rock", "components": { "@Spot": { "X": 1 } } },
          ],
        }
        """;

    [Case]
    public static void A_Server_gives_the_spawned_Entities_with_replicated_Components_a_Network_Id()
    {
        var scene = new Project().Add("scenes/squad.scene", Squad).Load("scenes/squad.scene");
        using var world = new World();
        var ids = new CountingAssigner();
        world.Scenes.Role = SceneRole.Server;
        world.Scenes.NetworkIds = ids;

        Harness.Spawn(world, scene);

        var instance = Harness.Last(world).Instance!;
        Assert.True(scene.HasReplicatedComponents);
        Assert.Equal(2, ids.Assigned.Count);
        Assert.Equal(Harness.Find(instance, "leader"), ids.Assigned[0]);
        Assert.Equal(Harness.Find(instance, "scout"), ids.Assigned[1]);
    }

    [Case]
    public static void A_Server_spawn_assigns_the_same_Network_Ids_in_the_same_order_every_time()
    {
        var scene = new Project().Add("scenes/squad.scene", Squad).Load("scenes/squad.scene");
        var orders = new int[2][];
        for (var run = 0; run < 2; run++)
        {
            using var world = new World();
            var ids = new CountingAssigner();
            world.Scenes.Role = SceneRole.Server;
            world.Scenes.NetworkIds = ids;
            Harness.Spawn(world, scene);
            Harness.Spawn(world, scene);
            orders[run] = [.. ids.Assigned.ConvertAll(e => (int)e.Index)];
        }

        Assert.Equal(4, orders[0].Length);
        Assert.SequenceEqual(orders[0], orders[1]);
    }

    [Case]
    public static void A_Server_spawn_of_a_Scene_with_no_replicated_Components_assigns_nothing()
    {
        var scene = new Project().Add("scenes/rock.scene", Scenery).Load("scenes/rock.scene");
        using var world = new World();
        var ids = new CountingAssigner();
        world.Scenes.Role = SceneRole.Server;
        world.Scenes.NetworkIds = ids;

        Harness.Spawn(world, scene);

        Assert.False(scene.HasReplicatedComponents);
        Assert.Equal(0, ids.Assigned.Count);
    }

    [Case]
    public static void A_local_World_spawns_replicated_Components_without_Network_Ids()
    {
        var scene = new Project().Add("scenes/squad.scene", Squad).Load("scenes/squad.scene");
        using var world = new World();
        var ids = new CountingAssigner();
        world.Scenes.NetworkIds = ids;

        Assert.Equal(SceneRole.Local, world.Scenes.Role);
        Harness.Spawn(world, scene);

        Assert.True(Harness.Last(world).Succeeded);
        Assert.Equal(0, ids.Assigned.Count);
        Assert.Equal(3, world.EntityCount);
    }

    [Case]
    public static void A_Client_does_not_spawn_a_Scene_with_replicated_Components()
    {
        var scene = new Project().Add("scenes/squad.scene", Squad).Load("scenes/squad.scene");
        using var world = new World();
        var ids = new CountingAssigner();
        world.Scenes.Role = SceneRole.Client;
        world.Scenes.NetworkIds = ids;

        var buffer = new CommandBuffer();
        var deferred = buffer.Spawn(scene);
        world.Apply(buffer);

        var spawned = Harness.Last(world);
        Assert.False(spawned.Succeeded);
        Assert.True(spawned.Message.Contains("Client", System.StringComparison.Ordinal), spawned.Message);
        Assert.Equal(0, world.EntityCount);
        Assert.False(world.IsAlive(buffer.Resolve(deferred)));
        Assert.Equal(0, ids.Assigned.Count);
    }

    [Case]
    public static void A_Client_spawns_a_Scene_that_has_no_replicated_Components()
    {
        var scene = new Project().Add("scenes/rock.scene", Scenery).Load("scenes/rock.scene");
        using var world = new World();
        world.Scenes.Role = SceneRole.Client;

        Harness.Spawn(world, scene);

        Assert.True(Harness.Last(world).Succeeded);
        Assert.Equal(1, world.EntityCount);
    }
}
