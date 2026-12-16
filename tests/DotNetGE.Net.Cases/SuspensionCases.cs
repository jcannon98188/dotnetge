using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Recordings;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Net.Cases;

/// <summary>
/// A Client whose application is suspended (ADR 0033) while the Server carries on: the Client's side is a Recording (ADR 0020) played on its headless layer, so
/// the suspension is exactly the Frames and the gap between them that the Recording holds, and the Server and the network run on the same virtual time.
/// </summary>
public static class SuspensionCases
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>A Client's Frames: three seconds of play, the final Suspending Frame, then a gap, then the Resumed Frame and three more seconds.</summary>
    private static Recording Session(TimeSpan suspendedFor)
    {
        var surface = new SurfaceDescription(1280, 720, 1f, 1);
        var frames = new List<RecordedFrame>();
        var now = TimeSpan.Zero;
        for (var i = 0; i < 180; i++)
        {
            now += Rig.Frame;
            frames.Add(new RecordedFrame(new FrameRequest(now, surface), ReadOnlyMemory<InputEvent>.Empty));
        }

        frames.Add(new RecordedFrame(new FrameRequest(now, surface, LifecycleState.Suspending), ReadOnlyMemory<InputEvent>.Empty));
        now += suspendedFor;
        frames.Add(new RecordedFrame(new FrameRequest(now, surface), new[] { new InputEvent(InputEventKind.Resumed, now) }));
        for (var i = 0; i < 180; i++)
        {
            now += Rig.Frame;
            frames.Add(new RecordedFrame(new FrameRequest(now, surface), ReadOnlyMemory<InputEvent>.Empty));
        }

        // The Recording goes through its own bytes, as one read from a file would.
        return Recording.FromBytes(new Recording(new RecordingStart(), frames).ToBytes());
    }

    /// <summary>Runs the Server and the network up to the time of <paramref name="frame"/>, then gives the Client its Frame.</summary>
    private static void Play(Rig rig, RecordedFrame frame)
    {
        while (rig.Server.Layer.Clock + Rig.Frame <= frame.Request.Timestamp)
        {
            rig.Network.Advance(Rig.Frame);
            rig.Server.Layer.Step(Rig.Frame);
        }

        rig.Clients[0].Layer.Play(frame);
    }

    [Case]
    public static void A_Recording_that_suspends_longer_than_the_timeout_makes_the_Client_rejoin_by_full_state_and_resync_its_clock()
    {
        using var rig = new Rig(clients: 1, server: new NetworkServerOptions { Timeout = TimeSpan.FromSeconds(5) }, client: new NetworkClientOptions { Timeout = Timeout });
        var client = rig.Clients[0];
        var joined = 0;
        var left = new List<string>();
        rig.Net.ClientJoined += _ => joined++;
        rig.Net.ClientLeft += (_, reason) => left.Add(reason);
        var world = rig.Server.World;
        var survivor = world.Create();
        world.Add(survivor, new Health { Value = 1 });
        var doomed = world.Create();
        world.Add(doomed, new Health { Value = 2 });
        var recording = Session(TimeSpan.FromSeconds(12));
        Entity mirroredSurvivor = default;
        var phase = 0;

        foreach (var frame in recording.Frames)
        {
            Play(rig, frame);
            if (frame.Request.Lifecycle == LifecycleState.Suspending)
            {
                Assert.Equal(1, client.Client!.Joins);
                Assert.True(rig.Converged(), "the Client was in step before it was suspended");
                Assert.True(client.Client.TryGetEntity(world.Get<NetworkId>(survivor).Value, out mirroredSurvivor), "mirrored");
                phase = 1;

                // While the Client is away the Server's World moves on: one Entity changes, one is destroyed, new ones appear.
                world.Get<Health>(survivor).Value = 100;
                world.Destroy(doomed);
                for (var i = 0; i < 5; i++)
                {
                    world.Add(world.Create(), new Position { X = i, Y = i });
                }
            }
        }

        Assert.Equal(1, phase);
        Assert.Equal(1, left.Count);
        Assert.Equal(2, joined);
        Assert.Equal(2, client.Client!.Joins);
        Assert.True(client.Client.LastDisconnectReason.Contains("suspend", StringComparison.OrdinalIgnoreCase), client.Client.LastDisconnectReason);

        Assert.True(rig.RunUntil(rig.Converged, 300), "the Client holds the Server's World again");
        Assert.True(client.Client.TryGetEntity(world.Get<NetworkId>(survivor).Value, out var after) && after == mirroredSurvivor, "an Entity that was there all along is the same Entity on the Client, not one made again");
        Assert.Equal(100, client.World.Get<Health>(after).Value);
        Assert.Equal(6, Rig.ClientState(client).Count);

        Assert.True(client.Client.ClockResyncs >= 1, "the Client set its tick clock again after the gap");
        var drift = Math.Abs(client.Client.EstimatedServerTick - rig.Net.Tick);
        Assert.True(drift <= 12, $"its estimate of the Server's tick is close again (off by {drift} ticks)");
    }

    [Case]
    public static void A_suspension_shorter_than_the_timeout_keeps_the_Connection()
    {
        using var rig = new Rig(clients: 1, client: new NetworkClientOptions { Timeout = Timeout });
        var client = rig.Clients[0];
        var left = new List<string>();
        rig.Net.ClientLeft += (_, reason) => left.Add(reason);
        var world = rig.Server.World;
        var entity = world.Create();
        world.Add(entity, new Health { Value = 1 });

        foreach (var frame in Session(TimeSpan.FromSeconds(3)).Frames)
        {
            Play(rig, frame);
            if (frame.Request.Lifecycle == LifecycleState.Suspending)
            {
                world.Get<Health>(entity).Value = 7;
            }
        }

        Assert.True(rig.RunUntil(rig.Converged, 300), "the Client caught up");
        Assert.Equal(1, client.Client!.Joins);
        Assert.Equal(0, left.Count);
    }
}
