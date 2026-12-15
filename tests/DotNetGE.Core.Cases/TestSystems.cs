using DotNetGE.Ecs;
using DotNetGE.Systems;

namespace DotNetGE.Core.Cases;

/// <summary>
/// A small game written as real [System] methods, so the generator's output (the registry <c>GeneratedSystems.All</c> of this assembly) runs
/// on every host the Cases run on.
/// </summary>
public static class TestSystems
{
    /// <summary>How many times the Exclusive System ran.</summary>
    public static int ExclusiveRuns { get; set; }

    [System(Phase.Startup)]
    public static void Spawn(CommandBuffer commands)
    {
        var walker = commands.Create();
        commands.Add(walker, new Position { X = 0, Y = 0 });
        commands.Add(walker, new Velocity { Dx = 1, Dy = 2, Dz = 0 });
        commands.Add(walker, new Health { Value = 2 });

        var statue = commands.Create();
        commands.Add(statue, new Position { X = 10, Y = 10 });
        commands.Add(statue, new Velocity { Dx = 1, Dy = 1, Dz = 0 });
        commands.Add(statue, new Health { Value = 1 });
        commands.Add<Frozen>(statue);

        var runner = commands.Create();
        commands.Add(runner, new Position { X = 5, Y = 5 });
        commands.Add(runner, new Velocity { Dx = -1, Dy = 0, Dz = 0 });
        commands.Add(runner, new Health { Value = 3 });
    }

    [System(Phase.Update)]
    [InSet("Vitals")]
    public static void Decay(ref Health health)
    {
        health.Value -= 1;
    }

    [System(Phase.Update)]
    [InSet("Motion")]
    [Without<Frozen>]
    public static void Move(ref Position position, in Velocity velocity)
    {
        position.X += (int)velocity.Dx;
        position.Y += (int)velocity.Dy;
    }

    [System(Phase.Update)]
    [After("Vitals")]
    public static void Reap(in Health health, Entity entity, CommandBuffer commands)
    {
        if (health.Value <= 0)
        {
            commands.Destroy(entity);
        }
    }

    [System(Phase.Update)]
    [After("Motion")]
    public static void Shift(ref Position position, in Health health)
    {
        position.Y += health.Value;
    }

    [System(Phase.Shutdown)]
    public static void CountRun(World world)
    {
        ExclusiveRuns += world.EntityCount;
    }
}
