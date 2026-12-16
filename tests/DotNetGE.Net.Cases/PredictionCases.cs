using System;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Net.Cases;

/// <summary>
/// Automatic value-only Client prediction (ADR 0005, ADR 0013): a Client runs its Prediction Set on its own Predicted Entities the moment it has an input, sends the input to the Server, and when a state
/// arrives that says how far the Server got, rewinds the Rewind Ring to that tick, takes the Server's values and re-runs the set over the inputs the Server has not seen yet. The expected values here do not
/// come from the prediction code: they come from a naive model, the sum of the inputs the Client has run, which the Server must agree with once its copy of the inputs has caught up.
/// </summary>
public static class PredictionCases
{
    private const int Frames = 300;

    [Case]
    public static void A_predicted_Client_moves_on_its_own_input_at_once_and_the_Server_agrees_when_the_network_settles()
    {
        var seed = CaseSeed.Use();
        var random = new SeededRandom(seed);
        using var scenario = new Scenario(Hostile(), (int)(seed & 0x7FFFFFFF));
        var ahead = 0;

        for (var frame = 0; frame < Frames; frame++)
        {
            scenario.Drive(random.NextInt(3) - 1);
            Assert.Equal(scenario.Expected, scenario.ClientX, $"[seed {seed}] frame {frame}: the predicted position is the sum of the inputs the Client has run");
            Assert.Equal(scenario.Ticks, (long)scenario.ClientStamina, $"[seed {seed}] frame {frame}: a column only the Client writes was rewound, so no tick was applied twice or lost");
            if (scenario.ClientX != scenario.ServerX)
            {
                ahead++;
            }
        }

        Assert.True(ahead > Frames / 2, $"[seed {seed}] the Server was behind the Client for {ahead} of {Frames} Frames: the Client really moved before the Server confirmed");
        Assert.True(scenario.Rig.Network.UnreliableLost > 0, $"[seed {seed}] the network lost nothing, so this proved little");
        Assert.True(scenario.PlayerClient.Reconciliations > 20, $"[seed {seed}] the Client reconciled {scenario.PlayerClient.Reconciliations} times");
        Assert.True(scenario.PlayerClient.ReplayedTicks > scenario.PlayerClient.Reconciliations, $"[seed {seed}] and re-ran ticks to do it");

        scenario.Settle();
        Assert.Equal(scenario.Expected, scenario.ServerX, $"[seed {seed}] the Server applied every input exactly once and in order");
        Assert.Equal(scenario.Expected, scenario.ClientX, $"[seed {seed}] and the Client still agrees");
    }

    [Case]
    public static void A_misprediction_is_corrected_by_the_Servers_state_and_the_inputs_the_Server_has_not_seen_are_replayed_over_it()
    {
        var seed = CaseSeed.Use();
        var random = new SeededRandom(seed);
        using var scenario = new Scenario(Hostile(), (int)(seed & 0x7FFFFFFF));
        const float Knockback = 50;

        for (var frame = 0; frame < 100; frame++)
        {
            scenario.Drive(random.NextInt(3) - 1);
        }

        // Something the Client cannot predict happens only on the Server.
        scenario.Rig.Server.World.Get<Position>(scenario.Player).X += Knockback;

        var corrected = false;
        for (var frame = 0; frame < 200; frame++)
        {
            scenario.Drive(random.NextInt(3) - 1);
            if (!corrected && scenario.ClientX != scenario.Expected)
            {
                corrected = true;
            }

            var expected = corrected ? scenario.Expected + Knockback : scenario.Expected;
            Assert.Equal(expected, scenario.ClientX, $"[seed {seed}] frame {frame}: before the Server's state arrives the Client is its prediction, from then on the Server's value plus the inputs it has not seen");
        }

        Assert.True(corrected, $"[seed {seed}] the knockback never reached the Client");
        scenario.Settle(Knockback);
        Assert.Equal(scenario.Expected + Knockback, scenario.ServerX, $"[seed {seed}] the Server holds the sum of the inputs and the knockback");
        Assert.Equal(scenario.ServerX, scenario.ClientX, $"[seed {seed}] and the Client converged to it");
    }

    [Case]
    public static void An_authoritative_tick_older_than_the_ring_skips_the_re_run_and_snaps_to_the_Server()
    {
        var seed = CaseSeed.Use();
        var random = new SeededRandom(seed);
        var slow = new LoopbackOptions { Latency = TimeSpan.FromMilliseconds(200) };
        using var scenario = new Scenario(slow, (int)(seed & 0x7FFFFFFF), rewindDepth: 4);

        // The first states can still reach back into a ring of 4 ticks (they arrive right after the Entity became Predicted); once the inputs they acknowledge are older, the Client only snaps.
        for (var frame = 0; frame < 60; frame++)
        {
            scenario.Drive(random.NextInt(3) - 1);
        }

        var warm = scenario.PlayerClient.Reconciliations;
        for (var frame = 0; frame < 140; frame++)
        {
            scenario.Drive(random.NextInt(3) - 1);
        }

        Assert.True(scenario.PlayerClient.PredictionSnaps > 0, $"[seed {seed}] the Server's state was older than the ring held and the Client snapped");
        Assert.Equal(warm, scenario.PlayerClient.Reconciliations, $"[seed {seed}] so nothing was re-run");
        scenario.Settle();
        Assert.Equal(scenario.Expected, scenario.ServerX, $"[seed {seed}] the Server still has every input");
        Assert.Equal(scenario.ServerX, scenario.ClientX, $"[seed {seed}] and the Client, which only snaps, converges to the Server once the inputs stop");
    }

    [Case]
    public static void A_Server_applies_input_only_for_Entities_the_Client_owns()
    {
        var seed = CaseSeed.Use();
        var random = new SeededRandom(seed);
        using var scenario = new Scenario(Hostile(), (int)(seed & 0x7FFFFFFF), clients: 2);
        var thief = scenario.Rig.Clients[1];
        Assert.True(thief.Client!.TryGetEntity(scenario.PlayerNetId, out var stolen), "the other Client sees the player");
        thief.World.Add<Predicted>(stolen);
        thief.World.Add(stolen, new MoveInput());

        for (var frame = 0; frame < 120; frame++)
        {
            thief.World.Get<MoveInput>(stolen).Dx = 3;
            scenario.Drive(random.NextInt(3) - 1);
        }

        scenario.Settle(converge: false);
        Assert.Equal(scenario.Expected, scenario.ServerX, $"[seed {seed}] the other Client's input for an Entity it does not own was ignored: the Server holds exactly the owner's inputs");
    }

    [Case]
    public static void A_stalled_Client_drops_the_ticks_it_owes_beyond_the_catch_up_cap_and_resynchronises_its_tick_clock_without_losing_its_prediction()
    {
        var seed = CaseSeed.Use();
        var random = new SeededRandom(seed);
        using var scenario = new Scenario(Hostile(), (int)(seed & 0x7FFFFFFF));

        for (var frame = 0; frame < 120; frame++)
        {
            scenario.Drive(random.NextInt(3) - 1);
        }

        var resyncs = scenario.PlayerClient.ClockResyncs;
        scenario.Drive(1, stall: TimeSpan.FromMilliseconds(400));
        Assert.Equal(GameOptions.DefaultMaxFixedUpdatesPerFrame, scenario.LastTicksRun, "the stalled Frame owed 24 Fixed Updates and ran the cap");
        Assert.Equal(scenario.Expected, scenario.ClientX, $"[seed {seed}] the Client is the sum of the inputs of the ticks it did run");

        for (var frame = 0; frame < 200; frame++)
        {
            scenario.Drive(random.NextInt(3) - 1);
            Assert.Equal(scenario.Expected, scenario.ClientX, $"[seed {seed}] frame {frame} after the stall");
            Assert.Equal(scenario.Ticks, (long)scenario.ClientStamina, $"[seed {seed}] frame {frame} after the stall: the ring still lines up with the dropped ticks");
        }

        Assert.True(scenario.PlayerClient.ClockResyncs > resyncs, "the Client's tick clock was far off after the stall and was set from the Server's tick instead of nudged");
        var off = Math.Abs(scenario.PlayerClient.EstimatedServerTick - scenario.Rig.Net.Tick);
        Assert.True(off <= ClockTolerance, $"[seed {seed}] the estimated Server tick is within {ClockTolerance} ticks (a hostile network's one way latency is about 4) of the real one, not {off}");
        scenario.Settle();
        Assert.Equal(scenario.Expected, scenario.ServerX, $"[seed {seed}] the Server applied every input of the ticks that ran");
        Assert.Equal(scenario.ServerX, scenario.ClientX, $"[seed {seed}] and the Client agrees");
    }

    /// <summary>How far, in ticks, the Client's estimate of the Server's tick may be from the truth: the one way latency of <see cref="Hostile"/> is about 4 ticks, and the estimate is nudged, not exact.</summary>
    private const long ClockTolerance = 12;

    private static LoopbackOptions Hostile() => new()
    {
        Latency = TimeSpan.FromMilliseconds(60),
        Jitter = TimeSpan.FromMilliseconds(20),
        LossRate = 0.2,
        ReorderRate = 0.2,
        MaxPacketSize = 512,
    };

    /// <summary>A Server with one player Entity owned by Client 0, which predicts it. The oracle, <see cref="Expected"/>, is the sum of the inputs the Client ran, counted from the ticks it was seen to run.</summary>
    private sealed class Scenario : IDisposable
    {
        private readonly TimeService _clientTime;
        private readonly Entity _mirror;

        public Scenario(LoopbackOptions network, int seed, int rewindDepth = RewindRing.DefaultDepth, int clients = 1)
        {
            Rig = new Rig(
                clients,
                network,
                seed,
                server: new NetworkServerOptions { InputComponents = [MoveInput.Descriptor] },
                client: new NetworkClientOptions
                {
                    InputComponents = [MoveInput.Descriptor],
                    Prediction = new PredictionOptions { Systems = GeneratedSystems.All, Set = "Predict", RewindDepth = rewindDepth },
                },
                serverSystems: GeneratedSystems.All);
            var world = Rig.Server.World;
            Player = world.Create();
            world.Add(Player, new Position());
            world.Add(Player, new MoveInput());
            world.Add(Player, new Stamina());
            Assert.True(Rig.RunUntil(() => Rig.Net.Clients.Count == clients), "the Clients joined");
            Rig.Net.SetOwner(Player, Rig.Net.Clients[0]);

            PlayerClient = Rig.Clients[0].Client!;
            PlayerNetId = 0;
            Assert.True(Rig.RunUntil(() => (PlayerNetId = world.TryGet(Player, out NetworkId id) ? id.Value : 0) != 0 && Rig.Clients.All(c => c.Client!.TryGetEntity(PlayerNetId, out _))), "the player reached the Clients");
            Assert.True(PlayerClient.TryGetEntity(PlayerNetId, out _mirror), "mirrored");
            var mine = Rig.Clients[0].World;
            mine.Add<Predicted>(_mirror);
            mine.Add(_mirror, new MoveInput());
            mine.Add(_mirror, new Stamina());
            _clientTime = Rig.Clients[0].Game.Services.Get<TimeService>();
            StartCount = _clientTime.FixedUpdateCount;
        }

        public Rig Rig { get; }

        public Entity Player { get; }

        public uint PlayerNetId { get; private set; }

        public NetworkClient PlayerClient { get; }

        public long StartCount { get; }

        /// <summary>The sum of the inputs of every tick the Client ran since it started predicting.</summary>
        public float Expected { get; private set; }

        /// <summary>How many ticks the Client ran since it started predicting.</summary>
        public long Ticks => _clientTime.FixedUpdateCount - StartCount;

        public int LastTicksRun { get; private set; }

        public float ClientX => Rig.Clients[0].World.Get<Position>(_mirror).X;

        public int ClientStamina => Rig.Clients[0].World.Get<Stamina>(_mirror).Ticks;

        public float ServerX => Rig.Server.World.Get<Position>(Player).X;

        /// <summary>Presses <paramref name="dx"/> for one Frame (or one Frame that was handed <paramref name="stall"/> of time) and adds what the Client ran to the oracle.</summary>
        public void Drive(float dx, TimeSpan? stall = null)
        {
            Rig.Clients[0].World.Get<MoveInput>(_mirror).Dx = dx;
            var before = _clientTime.FixedUpdateCount;
            if (stall is { } time)
            {
                Rig.Hitch(Rig.Clients[0], time);
            }
            else
            {
                Rig.StepOne();
            }

            LastTicksRun = (int)(_clientTime.FixedUpdateCount - before);
            Expected += dx * LastTicksRun;
        }

        /// <summary>Stops pressing anything and runs until the Server holds <see cref="Expected"/> plus <paramref name="extra"/> and every Client holds the Server's state.</summary>
        public void Settle(float extra = 0, bool converge = true)
        {
            var settled = Rig.RunUntil(() => Release() && ServerX == Expected + extra && (!converge || Rig.Converged()), 2400);
            Assert.True(settled, $"the network settled: the Server holds {ServerX}, the oracle says {Expected + extra}");
        }

        public void Dispose() => Rig.Dispose();

        private bool Release()
        {
            Rig.Clients[0].World.Get<MoveInput>(_mirror).Dx = 0;
            return true;
        }
    }
}
