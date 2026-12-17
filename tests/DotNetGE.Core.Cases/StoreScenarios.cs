using System.Collections.Generic;
using System.Globalization;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>What a random store System does, by channel number: Resources 0 to 2 (<see cref="ChannelA"/> to <see cref="ChannelC"/>), Events 0 and 1, and a Service use.</summary>
internal sealed record StoreSpec(
    string Name,
    Phase Phase,
    int Id,
    IReadOnlyList<int> ResourceReads,
    IReadOnlyList<int> ResourceWrites,
    int SendChannel,
    int ReadChannel,
    StoreService Service,
    IReadOnlyList<string> After);

/// <summary>The Service a random store System uses: none, the stateless Mixer with shared access, or the Scratch buffer exclusively.</summary>
internal enum StoreService
{
    None,
    SharedMixer,
    ExclusiveScratch,
}

/// <summary>
/// Random Systems over Resources, Events and Services for the Equivalence Harness (ADR 0003, ADR 0034). Each folds what it reads into a number with arithmetic
/// that does not commute and then writes, sends or uses a Service with it, so two Systems whose access conflicts give another World when they run in the other order.
/// All the state is in the World (Resources and Events), which is what the harness compares.
/// </summary>
internal static class StoreScenarios
{
    private static readonly ComponentDescriptor[] s_resources = [ChannelA.Descriptor, ChannelB.Descriptor, ChannelC.Descriptor];
    private static readonly ComponentDescriptor[] s_events = [SignalA.Descriptor, SignalB.Descriptor];

    public static Services MakeServices()
    {
        var services = new Services();
        services.Add(new Mixer());
        services.Add(new Scratch());
        return services;
    }

    public static SystemDescriptor Describe(StoreSpec spec) => Describe(spec, spec);

    /// <summary>Builds the descriptor of <paramref name="actual"/> declaring the access of <paramref name="declared"/>, which a Case may make smaller than what the body does.</summary>
    public static SystemDescriptor Describe(StoreSpec actual, StoreSpec declared)
    {
        var reads = new List<ComponentDescriptor>();
        foreach (var channel in declared.ResourceReads)
        {
            reads.Add(s_resources[channel]);
        }

        var writes = new List<ComponentDescriptor>();
        foreach (var channel in declared.ResourceWrites)
        {
            writes.Add(s_resources[channel]);
        }

        var sends = new List<ComponentDescriptor>();
        if (declared.SendChannel >= 0)
        {
            sends.Add(s_events[declared.SendChannel]);
        }

        var eventReads = new List<ComponentDescriptor>();
        if (declared.ReadChannel >= 0)
        {
            eventReads.Add(s_events[declared.ReadChannel]);
        }

        return new SystemDescriptor(
            actual.Name,
            actual.Phase,
            (world, _) => Run(actual, world),
            resourceReads: reads,
            resourceWrites: writes,
            eventSends: sends,
            eventReads: eventReads,
            serviceShared: declared.Service == StoreService.SharedMixer ? [typeof(Mixer)] : null,
            serviceExclusive: declared.Service == StoreService.ExclusiveScratch ? [typeof(Scratch)] : null,
            after: [.. actual.After]);
    }

    public static List<StoreSpec> RandomSpecs(ref SeededRandom random, int minSystems, int maxSystems)
    {
        var specs = new List<StoreSpec>();
        var count = minSystems + random.NextInt(maxSystems - minSystems + 1);
        for (var s = 0; s < count; s++)
        {
            var phase = random.NextInt(2) == 0 ? Phase.FixedUpdate : Phase.Update;
            var reads = new List<int>();
            var writes = new List<int>();
            for (var channel = 0; channel < s_resources.Length; channel++)
            {
                var how = random.NextInt(3);
                if (how == 1)
                {
                    reads.Add(channel);
                }
                else if (how == 2)
                {
                    writes.Add(channel);
                }
            }

            var send = -1;
            var read = -1;
            var eventKind = random.NextInt(4);
            if (eventKind == 1)
            {
                send = random.NextInt(s_events.Length);
            }
            else if (eventKind >= 2)
            {
                read = random.NextInt(s_events.Length);
            }

            var service = (StoreService)random.NextInt(3);
            if (reads.Count + writes.Count == 0 && send < 0 && read < 0 && service == StoreService.None)
            {
                writes.Add(random.NextInt(s_resources.Length));
            }

            var after = new List<string>();
            foreach (var earlier in specs)
            {
                if (earlier.Phase == phase && random.NextInt(6) == 0)
                {
                    after.Add(earlier.Name);
                }
            }

            specs.Add(new StoreSpec("T" + s.ToString("00", CultureInfo.InvariantCulture), phase, s + 1, reads, writes, send, read, service, after));
        }

        return specs;
    }

    /// <summary>A Scenario of random store Systems, running <paramref name="ticks"/> ticks of FixedUpdate then Update and ending each tick as a Game ends a Frame for Events.</summary>
    public static Scenario RandomScenario(ulong seed, int minSystems = 4, int maxSystems = 10, int ticks = 6)
    {
        var random = new SeededRandom((seed * 7919UL) + 29UL);
        var specs = RandomSpecs(ref random, minSystems, maxSystems);
        return Make("store seed " + seed.ToString(CultureInfo.InvariantCulture), specs, specs, seed, ticks);
    }

    /// <summary>A Scenario whose Systems do what <paramref name="actual"/> says and declare what <paramref name="declared"/> says.</summary>
    public static Scenario Make(string name, IReadOnlyList<StoreSpec> actual, IReadOnlyList<StoreSpec> declared, ulong seed, int ticks)
    {
        var descriptors = new List<SystemDescriptor>();
        for (var i = 0; i < actual.Count; i++)
        {
            descriptors.Add(Describe(actual[i], declared[i]));
        }

        return new Scenario(name, () => MakeWorld(seed), new Schedule(descriptors), RandomSystems.EveryTick(ticks))
        {
            AfterTick = world => world.EndEventFrame(),
            CreateServices = MakeServices,
        };
    }

    public static World MakeWorld(ulong seed)
    {
        var random = new SeededRandom(seed + 1);
        var world = new World();
        world.SetResource(new ChannelA { Value = random.NextInt(1000) });
        world.SetResource(new ChannelB { Value = random.NextInt(1000) });
        world.SetResource(new ChannelC { Value = random.NextInt(1000) });
        return world;
    }

    private static void Run(StoreSpec spec, World world)
    {
        long fold = spec.Id;
        foreach (var channel in spec.ResourceReads)
        {
            fold = unchecked((fold * 17) + ReadResource(world, channel));
        }

        if (spec.ReadChannel >= 0)
        {
            fold = FoldEvents(world, spec.ReadChannel, fold);
        }

        if (spec.Service == StoreService.SharedMixer)
        {
            fold = unchecked((fold * 7) + world.GetService<Mixer>().Mix(fold));
        }
        else if (spec.Service == StoreService.ExclusiveScratch)
        {
            fold = world.GetService<Scratch>().Fold(fold, spec.Id, fold >> 3);
        }

        foreach (var channel in spec.ResourceWrites)
        {
            WriteResource(world, channel, unchecked((ReadResource(world, channel) * 31) + fold));
        }

        if (spec.SendChannel >= 0)
        {
            var count = 1 + (int)(unchecked((ulong)fold) % 3);
            for (var i = 0; i < count; i++)
            {
                Send(world, spec.SendChannel, unchecked(fold + i));
            }
        }
    }

    private static long ReadResource(World world, int channel) => channel switch
    {
        0 => world.GetResource<ChannelA>().Value,
        1 => world.GetResource<ChannelB>().Value,
        _ => world.GetResource<ChannelC>().Value,
    };

    private static void WriteResource(World world, int channel, long value)
    {
        switch (channel)
        {
            case 0:
                world.GetResource<ChannelA>().Value = value;
                break;
            case 1:
                world.GetResource<ChannelB>().Value = value;
                break;
            default:
                world.GetResource<ChannelC>().Value = value;
                break;
        }
    }

    private static void Send(World world, int channel, long value)
    {
        if (channel == 0)
        {
            world.GetEventWriter<SignalA>().Send(new SignalA { Value = value });
        }
        else
        {
            world.GetEventWriter<SignalB>().Send(new SignalB { Value = value });
        }
    }

    private static long FoldEvents(World world, int channel, long fold)
    {
        if (channel == 0)
        {
            foreach (var signal in world.GetEventReader<SignalA>())
            {
                fold = unchecked((fold * 13) + signal.Value);
            }
        }
        else
        {
            foreach (var signal in world.GetEventReader<SignalB>())
            {
                fold = unchecked((fold * 13) + signal.Value);
            }
        }

        return fold;
    }
}
