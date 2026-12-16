using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Net.Cases;

/// <summary>What happens to a joined Client's World as the Server's changes: spawns, edits, removals, despawns, references and text (ADR 0005).</summary>
public static class DeltaCases
{
    private static Rig Joined(int clients = 1, LoopbackOptions? network = null, int seed = 1)
    {
        var rig = new Rig(clients, network, seed);
        Assert.True(rig.RunUntil(() => rig.Clients.All(c => c.Client!.State == NetworkClientState.Joined && c.Client.StatesApplied > 0)), "every Client joined");
        return rig;
    }

    private static void Settle(Rig rig) => Assert.True(rig.RunUntil(rig.Converged, 300), "the Clients converged on the Server's state");

    [Case]
    public static void A_change_after_the_join_reaches_the_Client_as_a_delta()
    {
        using var rig = Joined();
        var entity = rig.Server.World.Create();
        rig.Server.World.Add(entity, new Position { X = 1, Y = 1 });
        Settle(rig);
        var before = rig.Net.StateBytesSent;

        rig.Server.World.Get<Position>(entity).X = 42;
        Settle(rig);

        Assert.True(rig.Net.StateBytesSent - before < 64, "a one-field change sends a small delta, not the world");
        var id = rig.Server.World.Get<NetworkId>(entity).Value;
        Assert.True(rig.Clients[0].Client!.TryGetEntity(id, out var mirrored), "the Entity is on the Client");
        Assert.Equal(42f, rig.Clients[0].World.Get<Position>(mirrored).X);
    }

    [Case]
    public static void A_new_Entity_and_a_despawn_reach_the_Client()
    {
        using var rig = Joined();
        var world = rig.Server.World;
        var keep = world.Create();
        world.Add(keep, new Health { Value = 1 });
        var doomed = world.Create();
        world.Add(doomed, new Health { Value = 2 });
        Settle(rig);
        Assert.Equal(2, Rig.ClientState(rig.Clients[0]).Count);

        var doomedId = world.Get<NetworkId>(doomed).Value;
        world.Destroy(doomed);
        Settle(rig);

        Assert.Equal(1, Rig.ClientState(rig.Clients[0]).Count);
        Assert.False(rig.Clients[0].Client!.TryGetEntity(doomedId, out _), "the despawned Entity is gone from the Client");
    }

    [Case]
    public static void A_Component_added_and_removed_on_the_Server_follows_on_the_Client()
    {
        using var rig = Joined();
        var world = rig.Server.World;
        var entity = world.Create();
        world.Add(entity, new Position { X = 5, Y = 5 });
        Settle(rig);

        world.Add(entity, new Health { Value = 9 });
        world.Add<Visible>(entity);
        Settle(rig);
        var id = world.Get<NetworkId>(entity).Value;
        Assert.True(rig.Clients[0].Client!.TryGetEntity(id, out var mirrored), "mirrored");
        Assert.True(rig.Clients[0].World.Has<Health>(mirrored) && rig.Clients[0].World.Has<Visible>(mirrored), "the added Components arrived");

        world.Remove<Health>(entity);
        Settle(rig);
        Assert.False(rig.Clients[0].World.Has<Health>(mirrored), "the removed Component is gone");
        Assert.True(rig.Clients[0].World.Has<Visible>(mirrored), "the others stay");
    }

    [Case]
    public static void An_Entity_reference_is_mapped_through_Network_Ids()
    {
        using var rig = Joined();
        var world = rig.Server.World;
        var leader = world.Create();
        world.Add(leader, new Position { X = 1, Y = 1 });
        var follower = world.Create();
        world.Add(follower, new Follows { Target = leader });
        Settle(rig);

        var client = rig.Clients[0];
        Assert.True(client.Client!.TryGetEntity(world.Get<NetworkId>(leader).Value, out var mirroredLeader), "leader");
        Assert.True(client.Client.TryGetEntity(world.Get<NetworkId>(follower).Value, out var mirroredFollower), "follower");
        Assert.True(client.World.Get<Follows>(mirroredFollower).Target == mirroredLeader, "the reference points at the Client's own Entity, not the Server's handle");
    }

    [Case]
    public static void Text_travels_by_value()
    {
        using var rig = Joined();
        var world = rig.Server.World;
        var entity = world.Create();
        world.Add(entity, new Name { Value = world.Text.Create("Ada") });
        Settle(rig);

        world.Get<Name>(entity).Value = world.Text.Create("Grace");
        Settle(rig);

        var id = world.Get<NetworkId>(entity).Value;
        Assert.True(rig.Clients[0].Client!.TryGetEntity(id, out var mirrored), "mirrored");
        var client = rig.Clients[0];
        Assert.True(client.World.Text.TryGet(client.World.Get<Name>(mirrored).Value, out var text), "the Client has the text in its own Store");
        Assert.Equal("Grace", text.Text);
    }

    [Case]
    public static void Network_Ids_are_never_reused_while_a_Client_may_still_hold_them()
    {
        using var rig = Joined();
        var world = rig.Server.World;
        var first = world.Create();
        world.Add(first, new Health { Value = 1 });
        Settle(rig);
        var firstId = world.Get<NetworkId>(first).Value;

        world.Destroy(first);
        var second = world.Create();
        world.Add(second, new Health { Value = 2 });
        Settle(rig);

        Assert.NotEqual(firstId, world.Get<NetworkId>(second).Value);
    }

    [Case]
    public static void A_Client_that_joins_late_receives_everything_at_once()
    {
        using var rig = Joined();
        var world = rig.Server.World;
        for (var i = 0; i < 40; i++)
        {
            var entity = world.Create();
            world.Add(entity, new Position { X = i, Y = -i });
            world.Add(entity, new Health { Value = i });
        }

        Settle(rig);
        var late = rig.AddClient();
        Assert.True(rig.RunUntil(() => late.Client!.State == NetworkClientState.Joined && rig.Converged(), 300), "the late Client converged");
        Assert.Equal(40, Rig.ClientState(late).Count);
    }

    [Case]
    public static void A_state_larger_than_a_packet_goes_by_the_reliable_channel()
    {
        using var rig = Joined(network: new LoopbackOptions { MaxPacketSize = 256 });
        var world = rig.Server.World;
        for (var i = 0; i < 100; i++)
        {
            var entity = world.Create();
            world.Add(entity, new Position { X = i, Y = i });
        }

        Settle(rig);

        Assert.True(rig.Net.ReliableStatesSent > 0, "a state beyond the packet size used the reliable channel");
        Assert.Equal(100, Rig.ClientState(rig.Clients[0]).Count);
    }
}
