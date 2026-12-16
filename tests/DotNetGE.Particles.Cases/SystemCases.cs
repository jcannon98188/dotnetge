using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Particles.Cases;

/// <summary>
/// Emitters in a headless World (ADR 0014): the Update System takes a slice of the pool for an Emitter when it first has to spawn, clears it once, keeps it while the Emitter plays, gives it back after the
/// Emitter completes, refuses an Emitter when the pool is full, and destroys an Entity flagged to go in the Frame its Emitter completes. Nothing here touches a Device.
/// </summary>
public static class SystemCases
{
    private const double Step = 1.0 / 16;

    private static EmitterDefinition Burst(string name, int count = 10) => new()
    {
        Name = name,
        Duration = 0.25f,
        Bursts = [new ParticleBurst(0, count)],
        MaxParticles = 64,
        Lifetime = new ParticleRange(0.25f, 0.5f),
    };

    private static Entity AddEmitter(World world, EmitterHandle handle, bool destroyOnComplete = false, bool withTransform = true)
    {
        var entity = world.Create();
        world.Add(entity, Emitter.Create(handle, 1, destroyOnComplete));
        if (withTransform)
        {
            world.Add(entity, new WorldTransform { Matrix = Matrix4x4.Identity });
        }

        return entity;
    }

    [Case]
    public static void An_Emitter_gets_a_slice_that_is_cleared_once_and_given_back_after_it_completes()
    {
        var registry = new EmitterRegistry();
        var handle = registry.Register(Burst("burst"));
        var pool = new ParticlePool(4);
        var world = new World();
        var entity = AddEmitter(world, handle);
        var frames = new List<ParticleEmitterFrame>();
        var warnings = new List<string>();

        ParticleSystems.Update(world, null, pool, registry, Step, 1, frames, warnings.Add);

        Assert.Equal(1, frames.Count);
        Assert.True(frames[0].ClearSlice, "the first Frame of a slice clears it");
        Assert.Equal(1, pool.UsedBlocks);
        Assert.Equal(world.Get<Emitter>(entity).FirstBlock, frames[0].FirstBlock, "the Emitter records where its slice is");
        Assert.Equal(10u, frames[0].SpawnCount, "the burst at time 0 spawns in the first Frame");
        var first = frames[0].FirstBlock;

        long frame = 1;
        while ((world.Get<Emitter>(entity).Flags & EmitterFlags.Completed) == 0)
        {
            Assert.True(frame < 100, "the Emitter completes");
            frame++;
            ParticleSystems.Update(world, null, pool, registry, Step, frame, frames, warnings.Add);
            Assert.Equal(1, frames.Count, "the slice is kept while the Emitter lives, including the Frame it completes in");
            Assert.Equal(first, frames[0].FirstBlock, "the slice does not move");
            Assert.False(frames[0].ClearSlice, "only the first Frame clears");
            Assert.Equal(1, pool.UsedBlocks);
        }

        ParticleSystems.Update(world, null, pool, registry, Step, frame + 1, frames, warnings.Add);

        Assert.Equal(0, frames.Count, "a completed Emitter has nothing more to simulate");
        Assert.Equal(0, pool.UsedBlocks, "its slice is back in the pool");
        Assert.Equal(-1, world.Get<Emitter>(entity).FirstBlock);
        Assert.Equal(0, warnings.Count);
    }

    [Case]
    public static void An_Entity_flagged_to_be_destroyed_goes_in_the_Frame_its_Emitter_completes()
    {
        var registry = new EmitterRegistry();
        var handle = registry.Register(Burst("burst"));
        var pool = new ParticlePool(4);
        var world = new World();
        var going = AddEmitter(world, handle, destroyOnComplete: true);
        var staying = AddEmitter(world, handle);
        var frames = new List<ParticleEmitterFrame>();
        var commands = new CommandBuffer();

        long frame = 0;
        var destroyedIn = -1L;
        while (frame < 100 && destroyedIn < 0)
        {
            frame++;
            commands.Clear();
            ParticleSystems.Update(world, commands, pool, registry, Step, frame, frames);
            var completedNow = (world.Get<Emitter>(going).Flags & EmitterFlags.Completed) != 0;
            Assert.Equal(completedNow ? 1 : 0, commands.Count, $"Frame {frame}: the Entity is destroyed exactly when its Emitter completes");
            world.Apply(commands);
            if (!world.IsAlive(going))
            {
                destroyedIn = frame;
            }
        }

        Assert.True(destroyedIn > 1, "the Entity goes after it has played");
        Assert.Equal(destroyedIn, world.Get<Emitter>(staying).CompletedFrame, "the other Emitter, with the same Definition, completes in the same Frame");
        Assert.True(world.IsAlive(staying), "an Emitter without the flag leaves its Entity alone");
    }

    [Case]
    public static void An_Emitter_that_cannot_get_a_slice_does_not_spawn_and_warns_until_one_is_free()
    {
        var registry = new EmitterRegistry();
        var handle = registry.Register(Burst("burst"));
        var pool = new ParticlePool(1);
        var world = new World();
        var holder = AddEmitter(world, handle);
        var waiting = AddEmitter(world, handle);
        var frames = new List<ParticleEmitterFrame>();
        var warnings = new List<string>();

        ParticleSystems.Update(world, null, pool, registry, Step, 1, frames, warnings.Add);

        Assert.Equal(1, frames.Count, "only the Emitter that got a slice is simulated");
        Assert.Equal(1, warnings.Count, "one warning for the one that could not");
        Assert.True(warnings[0].Contains("burst"), "the warning names the Definition: " + warnings[0]);
        Assert.Equal(1, pool.Rejected, "the pool counts the refusal");
        Assert.Equal(-1, world.Get<Emitter>(waiting).FirstBlock);
        Assert.Equal(0.0, world.Get<Emitter>(waiting).Time, "an Emitter without a slice does not play");
        Assert.Equal(0L, world.Get<Emitter>(waiting).Spawned);

        long frame = 1;
        while (frame < 200 && world.Get<Emitter>(waiting).FirstBlock < 0)
        {
            frame++;
            ParticleSystems.Update(world, null, pool, registry, Step, frame, frames, warnings.Add);
        }

        Assert.True(world.Get<Emitter>(waiting).FirstBlock == 0, "the waiting Emitter gets the slice the first one gave back");
        Assert.True((world.Get<Emitter>(holder).Flags & EmitterFlags.Completed) != 0, "it got it after the first one completed");
        Assert.Equal(frames.Count, 1);
        Assert.True(frames[0].ClearSlice, "a slice that changed hands is cleared again");
        Assert.Equal(10u, frames[0].SpawnCount, "and the waiting Emitter starts from its beginning");
    }

    [Case]
    public static void An_Emitter_with_a_Definition_that_is_not_registered_warns_and_takes_no_slice()
    {
        var registry = new EmitterRegistry();
        var pool = new ParticlePool(4);
        var world = new World();
        var entity = AddEmitter(world, new EmitterHandle(7));
        var frames = new List<ParticleEmitterFrame>();
        var warnings = new List<string>();

        ParticleSystems.Update(world, null, pool, registry, Step, 1, frames, warnings.Add);

        Assert.Equal(0, frames.Count);
        Assert.Equal(1, warnings.Count);
        Assert.True(warnings[0].Contains('7'), "the warning names the handle: " + warnings[0]);
        Assert.Equal(0, pool.UsedBlocks);
        Assert.Equal(-1, world.Get<Emitter>(entity).FirstBlock);
    }

    [Case]
    public static void An_Emitter_without_a_Transform_is_ignored_and_a_destroyed_Entity_gives_its_slice_back()
    {
        var registry = new EmitterRegistry();
        var handle = registry.Register(new EmitterDefinition { Name = "long", Duration = 100, Looping = true, Rate = 10, MaxParticles = 64 });
        var pool = new ParticlePool(4);
        var world = new World();
        AddEmitter(world, handle, withTransform: false);
        var placed = AddEmitter(world, handle);
        var frames = new List<ParticleEmitterFrame>();

        ParticleSystems.Update(world, null, pool, registry, Step, 1, frames);
        Assert.Equal(1, frames.Count, "only the Emitter on an Entity with a WorldTransform plays");
        Assert.Equal(1, pool.UsedBlocks);

        world.Destroy(placed);
        ParticleSystems.Update(world, null, pool, registry, Step, 2, frames);

        Assert.Equal(0, frames.Count);
        Assert.Equal(0, pool.UsedBlocks, "an Emitter that is gone is not kept, so the sweep frees its slice");
    }

    [Case]
    public static void A_paused_Emitter_keeps_its_slice_and_simulates_with_no_time()
    {
        var registry = new EmitterRegistry();
        var handle = registry.Register(new EmitterDefinition { Name = "long", Duration = 100, Looping = true, Rate = 10, MaxParticles = 64 });
        var pool = new ParticlePool(2);
        var world = new World();
        var entity = AddEmitter(world, handle);
        var frames = new List<ParticleEmitterFrame>();
        ParticleSystems.Update(world, null, pool, registry, Step, 1, frames);
        world.Get<Emitter>(entity).Flags &= ~EmitterFlags.Playing;

        ParticleSystems.Update(world, null, pool, registry, Step, 2, frames);

        Assert.Equal(1, frames.Count, "a paused Emitter stays in the table, because the block owners are rewritten from it");
        Assert.Equal(0f, frames[0].DeltaSeconds, "and its Particles do not move");
        Assert.Equal(0u, frames[0].SpawnCount);
        Assert.Equal(1, pool.UsedBlocks);
    }
}
