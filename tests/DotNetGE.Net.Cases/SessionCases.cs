using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Net.Cases;

/// <summary>The handshake, who a Client sees, how often it hears, and when a silent peer is let go (ADR 0005).</summary>
public static class SessionCases
{
    private static void Join(Rig rig) =>
        Assert.True(rig.RunUntil(() => rig.Clients.All(c => c.Client!.State == NetworkClientState.Joined && c.Client.StatesApplied > 0)), "every Client joined");

    [Case]
    public static void A_Client_built_from_different_content_is_rejected_by_name()
    {
        using var rig = new Rig(clients: 1, server: new NetworkServerOptions { BuildId = 7 }, client: new NetworkClientOptions { BuildId = 8 });
        var rejected = new List<string>();
        rig.Net.ClientRejected += (_, reason) => rejected.Add(reason);

        Assert.True(rig.RunUntil(() => rig.Clients[0].Client!.State == NetworkClientState.Rejected), "the Client was refused");

        Assert.True(rig.Clients[0].Client!.RejectReason.Contains("build", StringComparison.OrdinalIgnoreCase), rig.Clients[0].Client!.RejectReason);
        Assert.Equal(1, rejected.Count);
        Assert.Equal(0, rig.Net.Clients.Count);
        Assert.Equal(0, rig.Clients[0].Client!.StatesApplied);
    }

    [Case]
    public static void A_Client_with_a_different_set_of_replicated_Components_is_rejected_by_name()
    {
        var withoutHealth = GeneratedComponents.All.Where(d => d.StableId != Health.Descriptor.StableId).ToArray();
        using var rig = new Rig(clients: 1, client: new NetworkClientOptions { Components = withoutHealth });

        Assert.True(rig.RunUntil(() => rig.Clients[0].Client!.State == NetworkClientState.Rejected), "the Client was refused");

        Assert.True(rig.Clients[0].Client!.RejectReason.Contains("schema", StringComparison.OrdinalIgnoreCase), rig.Clients[0].Client!.RejectReason);
    }

    [Case]
    public static void A_Server_with_Clients_reports_them_and_tells_when_they_leave()
    {
        using var rig = new Rig(clients: 2);
        var joined = new List<ConnectionId>();
        var left = new List<string>();
        rig.Net.ClientJoined += joined.Add;
        rig.Net.ClientLeft += (_, reason) => left.Add(reason);
        Join(rig);
        Assert.Equal(2, rig.Net.Clients.Count);
        Assert.Equal(2, joined.Count);

        rig.Clients[0].Client!.Disconnect();
        Assert.True(rig.RunUntil(() => rig.Net.Clients.Count == 1), "the Server noticed the Client leave");

        Assert.Equal(1, left.Count);
        Assert.Equal(NetworkClientState.Disconnected, rig.Clients[0].Client!.State);
    }

    [Case]
    public static void A_Server_drops_a_Client_that_goes_silent()
    {
        using var rig = new Rig(clients: 1, server: new NetworkServerOptions { Timeout = TimeSpan.FromSeconds(2) });
        var left = new List<string>();
        rig.Net.ClientLeft += (_, reason) => left.Add(reason);
        Join(rig);

        // The Client's Game stops being stepped (a frozen process), while the Server and the network carry on.
        for (var i = 0; i < 60 * 3; i++)
        {
            rig.Network.Advance(Rig.Frame);
            rig.Server.Layer.Step(Rig.Frame);
        }

        Assert.Equal(0, rig.Net.Clients.Count);
        Assert.Equal(1, left.Count);
        Assert.True(left[0].Contains("no packet", StringComparison.OrdinalIgnoreCase), left[0]);
    }

    [Case]
    public static void A_relevance_filter_decides_what_each_Client_sees()
    {
        using var rig = new Rig(clients: 2);
        var world = rig.Server.World;
        var shared = world.Create();
        world.Add(shared, new Health { Value = 1 });
        var secret = world.Create();
        world.Add(secret, new Health { Value = 2 });
        rig.Net.Assign(shared);
        rig.Net.Assign(secret);
        Join(rig);
        var blind = rig.Net.Clients[1];
        Func<ConnectionId, Entity, bool> hidesSecretFromBlind = (client, entity) => !(client == blind && entity == secret);
        rig.Net.RelevanceFilter = hidesSecretFromBlind;

        // Which Client holds which connection is the network's business: one of the two is blind, so the counts they see are one and two.
        Assert.True(rig.RunUntil(() => Counts(rig).SequenceEqual([1, 2])), "each Client sees what is relevant to it");

        // The filter can change its mind: the Entity then appears, and disappears again when it stops being relevant.
        rig.Net.RelevanceFilter = null;
        Assert.True(rig.RunUntil(() => Counts(rig).SequenceEqual([2, 2])), "an Entity that becomes relevant is sent");
        rig.Net.RelevanceFilter = hidesSecretFromBlind;
        Assert.True(rig.RunUntil(() => Counts(rig).SequenceEqual([1, 2])), "an Entity that stops being relevant is removed");
    }

    private static int[] Counts(Rig rig) => rig.Clients.Select(c => Rig.ClientState(c).Count).Order().ToArray();

    [Case]
    public static void A_Client_can_be_sent_state_less_often()
    {
        using var rig = new Rig(clients: 2, server: new NetworkServerOptions { SendInterval = 1 });
        Join(rig);
        rig.Net.SetSendInterval(rig.Net.Clients[1], 10);
        var entity = rig.Server.World.Create();
        rig.Server.World.Add(entity, new Health { Value = 0 });
        Assert.True(rig.RunUntil(rig.Converged), "both converge");

        var before = rig.Clients.Select(c => c.Client!.StatesApplied).ToArray();
        for (var i = 0; i < 60; i++)
        {
            rig.Server.World.Get<Health>(entity).Value++;
            rig.StepOne();
        }

        var heard = rig.Clients.Select((c, i) => (Interval: c.Client!.ServerSendInterval, States: c.Client.StatesApplied - before[i])).OrderBy(h => h.Interval).ToArray();
        Assert.Equal(1, heard[0].Interval);
        Assert.Equal(10, heard[1].Interval);
        Assert.True(heard[0].States > heard[1].States * 3, $"the slower Client heard much less often ({heard[0].States} against {heard[1].States} states)");
        Assert.True(heard[1].States > 0, "but it still heard");
    }
}
