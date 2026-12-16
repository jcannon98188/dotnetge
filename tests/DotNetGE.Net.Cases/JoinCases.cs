using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Net.Cases;

/// <summary>Joining a Server: the handshake, the full state a Client receives, and the deltas that follow (ADR 0005).</summary>
public static class JoinCases
{
    [Case]
    public static void A_Client_joins_a_Server_and_receives_the_full_state()
    {
        using var rig = new Rig();
        var world = rig.Server.World;
        var a = world.Create();
        world.Add(a, new Position { X = 1, Y = 2 });
        world.Add(a, new Health { Value = 10 });
        var b = world.Create();
        world.Add(b, new Position { X = -3, Y = 4.5f });
        world.Add(world.Create(), new Private { Secret = 7 });

        var client = rig.Clients[0];
        Assert.True(rig.RunUntil(() => client.Client!.State == NetworkClientState.Joined && client.Client.StatesApplied > 0), "the Client joined");

        Assert.Equal(1, client.Client!.Joins);
        Assert.Equal(2, Rig.ClientState(client).Count);
        Assert.True(rig.Converged(), "the Client holds the Server's replicated state");
        Assert.SequenceEqual(rig.ServerState().Values, Rig.ClientState(client).Values);
    }

    [Case]
    public static void Only_replicated_Components_cross_the_network()
    {
        using var rig = new Rig();
        var world = rig.Server.World;
        var entity = world.Create();
        world.Add(entity, new Position { X = 1, Y = 1 });
        world.Add(entity, new Private { Secret = 99 });

        var client = rig.Clients[0];
        Assert.True(rig.RunUntil(() => client.Client!.StatesApplied > 0), "the Client has the state");

        Assert.True(client.Client!.TryGetEntity(rig.Server.World.Get<NetworkId>(entity).Value, out var mirrored), "the Entity exists on the Client");
        Assert.True(client.World.Has<Position>(mirrored), "the replicated Component arrived");
        Assert.False(client.World.Has<Private>(mirrored), "a Component that is not replicated stays on its side");
    }
}
