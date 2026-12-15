using System.Collections.Generic;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>The deterministic serial order of a Phase (ADR 0003): constraints and System Sets, ties broken by registration order.</summary>
public static class ScheduleOrderCases
{
    [Case]
    public static void Unconstrained_Systems_run_in_registration_order()
    {
        var schedule = new Schedule([Sys.Make("C", Phase.Update), Sys.Make("A", Phase.Update), Sys.Make("B", Phase.Update)]);

        Assert.SequenceEqual(["C", "A", "B"], Names(schedule, Phase.Update));
    }

    [Case]
    public static void After_and_Before_constraints_reorder_and_ties_still_follow_registration_order()
    {
        var schedule = new Schedule(
        [
            Sys.Make("Render", Phase.Update, after: ["Move"]),
            Sys.Make("Audio", Phase.Update),
            Sys.Make("Move", Phase.Update),
            Sys.Make("Input", Phase.Update, before: ["Move"]),
        ]);

        // Kahn's algorithm always takes the earliest-registered ready System: Audio, Input, Move, Render.
        Assert.SequenceEqual(["Audio", "Input", "Move", "Render"], Names(schedule, Phase.Update));
    }

    [Case]
    public static void A_constraint_naming_a_System_Set_applies_to_every_member()
    {
        var schedule = new Schedule(
        [
            Sys.Make("Draw", Phase.Update, after: ["Physics"]),
            Sys.Make("Collide", Phase.Update, sets: ["Physics"]),
            Sys.Make("Integrate", Phase.Update, sets: ["Physics"]),
            Sys.Make("Spawn", Phase.Update, before: ["Physics"]),
        ]);

        Assert.SequenceEqual(["Spawn", "Collide", "Integrate", "Draw"], Names(schedule, Phase.Update));
    }

    [Case]
    public static void A_Phase_orders_only_its_own_Systems()
    {
        var schedule = new Schedule([Sys.Make("U", Phase.Update), Sys.Make("F", Phase.FixedUpdate), Sys.Make("S", Phase.Startup)]);

        Assert.SequenceEqual(["U"], Names(schedule, Phase.Update));
        Assert.SequenceEqual(["F"], Names(schedule, Phase.FixedUpdate));
        Assert.SequenceEqual(["S"], Names(schedule, Phase.Startup));
        Assert.Equal(0, schedule.Order(Phase.Render).Count);
    }

    [Case]
    public static void A_name_resolves_by_full_name_or_by_unique_trailing_segments()
    {
        var schedule = new Schedule(
        [
            Sys.Make("Game.Rendering.Draw", Phase.Update, after: ["Movement.Move"]),
            Sys.Make("Game.Movement.Move", Phase.Update),
        ]);

        Assert.SequenceEqual(["Game.Movement.Move", "Game.Rendering.Draw"], Names(schedule, Phase.Update));
    }

    [Case]
    public static void An_ordering_cycle_is_an_error_naming_the_Systems_in_it()
    {
        var error = Assert.Throws<ScheduleException>(() => new Schedule(
        [
            Sys.Make("Alpha", Phase.Update, after: ["Beta"]),
            Sys.Make("Beta", Phase.Update, after: ["Gamma"]),
            Sys.Make("Gamma", Phase.Update, after: ["Alpha"]),
            Sys.Make("Free", Phase.Update),
        ]));

        Assert.Equal("DNGECO017", error.Code);
        Assert.True(error.Message.Contains("Alpha", System.StringComparison.Ordinal) && error.Message.Contains("Beta", System.StringComparison.Ordinal) && error.Message.Contains("Gamma", System.StringComparison.Ordinal), error.Message);
        Assert.False(error.Message.Contains("Free", System.StringComparison.Ordinal), error.Message);
    }

    [Case]
    public static void A_constraint_naming_nothing_is_an_error()
    {
        var error = Assert.Throws<ScheduleException>(() => new Schedule([Sys.Make("A", Phase.Update, after: ["Ghost"])]));

        Assert.Equal("DNGECO016", error.Code);
    }

    [Case]
    public static void A_constraint_that_only_reaches_other_Phases_is_an_error()
    {
        var error = Assert.Throws<ScheduleException>(() => new Schedule(
        [
            Sys.Make("A", Phase.Update, after: ["B"]),
            Sys.Make("B", Phase.FixedUpdate),
        ]));

        Assert.Equal("DNGECO018", error.Code);
    }

    [Case]
    public static void Two_Systems_with_one_name_are_an_error()
    {
        var error = Assert.Throws<ScheduleException>(() => new Schedule([Sys.Make("A", Phase.Update), Sys.Make("A", Phase.Render)]));

        Assert.Equal("DNGECO019", error.Code);
    }

    [Case]
    public static void A_System_may_not_declare_the_same_Component_as_read_and_written()
    {
        Assert.Throws<System.ArgumentException>(() => Sys.Make("A", Phase.Update, reads: [Health.Descriptor], writes: [Health.Descriptor]));
    }

    private static List<string> Names(Schedule schedule, Phase phase) => schedule.Order(phase).Select(s => s.Name).ToList();
}

/// <summary>Builds <see cref="SystemDescriptor"/>s for Cases that do not care what the System does.</summary>
internal static class Sys
{
    public static SystemDescriptor Make(
        string name,
        Phase phase,
        IReadOnlyList<ComponentDescriptor>? reads = null,
        IReadOnlyList<ComponentDescriptor>? writes = null,
        bool exclusive = false,
        bool commands = false,
        string[]? sets = null,
        string[]? before = null,
        string[]? after = null,
        SystemAction? run = null) =>
        new(name, phase, run ?? ((_, _) => { }), reads, writes, isExclusive: exclusive, usesCommands: commands, sets: sets, before: before, after: after);
}
