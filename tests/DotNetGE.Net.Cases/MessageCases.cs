using System.Collections.Generic;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Net.Cases;

/// <summary>[NetMessage]s: plain data sent either way, with Entity fields mapped through Network Ids (ADR 0005).</summary>
public static class MessageCases
{
    private static Rig Joined(int clients = 1, LoopbackOptions? network = null, int seed = 1)
    {
        var rig = new Rig(clients, network, seed);
        Assert.True(rig.RunUntil(() => rig.Clients.All(c => c.Client!.State == NetworkClientState.Joined && c.Client.StatesApplied > 0)), "every Client joined");
        return rig;
    }

    [Case]
    public static void The_generator_describes_a_message_by_its_fields()
    {
        var descriptor = Ping.Descriptor;

        Assert.Equal("DotNetGE.Net.Cases.Ping", descriptor.Name);
        Assert.Equal(2, descriptor.Fields.Length);
        Assert.Equal("Sequence", descriptor.Fields[0].Name);
        Assert.Equal("About", descriptor.Fields[1].Name);
        Assert.Equal(ComponentFieldKind.Entity, descriptor.Fields[1].Kind);
        Assert.True(GeneratedNetMessages.All.Contains(Ping.Descriptor) && GeneratedNetMessages.All.Contains(Chat.Descriptor), "both messages are registered");
        Assert.NotEqual(Ping.Descriptor.StableId, Chat.Descriptor.StableId);
    }

    [Case]
    public static void A_Client_message_reaches_the_Server_with_its_Entity_mapped()
    {
        using var rig = Joined();
        var target = rig.Server.World.Create();
        rig.Server.World.Add(target, new Health { Value = 5 });
        Assert.True(rig.RunUntil(rig.Converged), "the Entity is replicated");
        Assert.True(rig.Clients[0].Client!.TryGetEntity(rig.Server.World.Get<NetworkId>(target).Value, out var mirrored), "mirrored");

        Assert.True(rig.Clients[0].Client!.Send(new Ping { Sequence = 12, About = mirrored }), "sent");
        var received = new List<ReceivedMessage<Ping>>();
        Assert.True(rig.RunUntil(() => rig.Net.TakeMessages(received) > 0), "the Server received it");

        Assert.Equal(12, received[0].Message.Sequence);
        Assert.True(received[0].Message.About == target, "the Entity is the Server's own, not the Client's handle");
        Assert.Equal(rig.Net.Clients[0], received[0].From);
    }

    [Case]
    public static void A_Server_message_reaches_one_Client_or_all_of_them()
    {
        using var rig = Joined(clients: 2);
        var target = rig.Server.World.Create();
        rig.Server.World.Add(target, new Health { Value = 5 });
        Assert.True(rig.RunUntil(rig.Converged), "the Entity is replicated");

        rig.Net.Broadcast(new Ping { Sequence = 3, About = target });
        var counts = new int[2];
        var last = new Ping[2];
        Assert.True(rig.RunUntil(() =>
        {
            for (var i = 0; i < 2; i++)
            {
                var into = new List<ReceivedMessage<Ping>>();
                if (rig.Clients[i].Client!.TakeMessages(into) > 0)
                {
                    counts[i] += into.Count;
                    last[i] = into[^1].Message;
                }
            }

            return counts[0] > 0 && counts[1] > 0;
        }), "both Clients received the broadcast");

        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(3, last[i].Sequence);
            Assert.True(rig.Clients[i].Client!.TryGetEntity(rig.Server.World.Get<NetworkId>(target).Value, out var mirrored) && last[i].About == mirrored, "the Entity is the Client's own");
        }

        Assert.True(rig.Net.Send(rig.Net.Clients[0], new Chat { Channel = 1, Value = 2.5 }), "sent to one");
        Assert.True(rig.RunUntil(() => rig.Clients.Sum(c => { var into = new List<ReceivedMessage<Chat>>(); return c.Client!.TakeMessages(into); }) == 1), "exactly one Client received it");
    }

    [Case]
    public static void Messages_keep_their_order_on_the_reliable_channel_over_a_bad_network()
    {
        using var rig = Joined(network: new LoopbackOptions { LossRate = 0.3, ReorderRate = 0.3, Jitter = System.TimeSpan.FromMilliseconds(40) }, seed: 5);

        for (var i = 0; i < 50; i++)
        {
            Assert.True(rig.Clients[0].Client!.Send(new Chat { Channel = i, Value = i * 0.5 }, Channel.ReliableOrdered), "sent");
        }

        var received = new List<ReceivedMessage<Chat>>();
        Assert.True(rig.RunUntil(() =>
        {
            rig.Net.TakeMessages(received);
            return received.Count >= 50;
        }, 1200), "all of them arrived");

        Assert.SequenceEqual(Enumerable.Range(0, 50), received.Select(m => m.Message.Channel));
    }

    [Case]
    public static void A_message_the_network_was_not_given_cannot_be_sent()
    {
        using var rig = Joined();

        Assert.Throws<System.ArgumentException>(() => rig.Net.Broadcast(new Unregistered { Value = 1 }));
    }
}

/// <summary>A struct that is not a [NetMessage], so no network knows it.</summary>
public struct Unregistered : INetMessage
{
    public int Value;

    public static NetMessageDescriptor Descriptor { get; } = new(1, "Unregistered", 4, [new ComponentField("Value", 0, 4, ComponentFieldKind.Int32)]);
}
