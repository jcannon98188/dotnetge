using System;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>Command Buffers: structural changes are recorded, then applied by the World at a safe point.</summary>
public static class CommandBufferCases
{
    [Case]
    public static void Nothing_changes_until_the_buffer_is_applied()
    {
        using var world = new World();
        var e = world.Create();
        var buffer = new CommandBuffer();

        buffer.Add(e, new Health { Value = 4 });
        var created = buffer.Create();
        buffer.Destroy(e);

        Assert.Equal(3, buffer.Count);
        Assert.False(world.Has<Health>(e));
        Assert.True(world.IsAlive(e));
        Assert.Equal(1, world.EntityCount);
        Assert.True(created.IsDeferred);
        Assert.False(world.IsAlive(created));
    }

    [Case]
    public static void Applying_creates_entities_and_resolves_their_deferred_handles()
    {
        using var world = new World();
        var buffer = new CommandBuffer();
        var first = buffer.Create();
        var second = buffer.Create();
        buffer.Add(first, new Position { X = 1, Y = 2 });
        buffer.Add(second, new Position { X = 3, Y = 4 });
        buffer.Add<Marker>(second);

        var result = world.Apply(buffer);

        Assert.Equal(5, result.Applied);
        Assert.Equal(0, result.Skipped);
        var a = buffer.Resolve(first);
        var b = buffer.Resolve(second);
        Assert.True(world.IsAlive(a));
        Assert.NotEqual(a, b);
        Assert.Equal(2, world.Get<Position>(a).Y);
        Assert.Equal(3, world.Get<Position>(b).X);
        Assert.True(world.Has<Marker>(b));
        Assert.False(world.Has<Marker>(a));
    }

    [Case]
    public static void Commands_apply_in_the_order_they_were_recorded()
    {
        using var world = new World();
        var e = world.Create();
        var buffer = new CommandBuffer();
        buffer.Add(e, new Health { Value = 1 });
        buffer.Remove<Health>(e);
        buffer.Add(e, new Health { Value = 2 });
        buffer.Add(e, new Health { Value = 3 });
        buffer.Add(e, new Position { X = 9, Y = 9 });
        buffer.Remove<Position>(e);

        world.Apply(buffer);

        Assert.Equal(3, world.Get<Health>(e).Value);
        Assert.False(world.Has<Position>(e));
    }

    [Case]
    public static void A_command_for_a_destroyed_entity_is_skipped_and_counted()
    {
        using var world = new World();
        var e = world.Create();
        var other = world.Create();
        var buffer = new CommandBuffer();
        buffer.Destroy(e);
        buffer.Add(e, new Health { Value = 1 });
        buffer.Destroy(e);
        buffer.Add(other, new Health { Value = 7 });

        var result = world.Apply(buffer);

        Assert.Equal(2, result.Applied);
        Assert.Equal(2, result.Skipped);
        Assert.False(world.IsAlive(e));
        Assert.Equal(7, world.Get<Health>(other).Value);
    }

    [Case]
    public static void A_stale_handle_in_a_buffer_never_touches_the_entity_that_reuses_its_slot()
    {
        using var world = new World();
        var old = world.Create();
        var buffer = new CommandBuffer();
        buffer.Add(old, new Health { Value = 666 });
        buffer.Destroy(old);
        world.Destroy(old);
        var fresh = world.Create();
        Assert.Equal(old.Index, fresh.Index);

        var result = world.Apply(buffer);

        Assert.Equal(2, result.Skipped);
        Assert.True(world.IsAlive(fresh));
        Assert.False(world.Has<Health>(fresh));
    }

    [Case]
    public static void A_buffer_applies_once_and_can_be_cleared_and_reused()
    {
        using var world = new World();
        var buffer = new CommandBuffer();
        buffer.Create();
        world.Apply(buffer);

        Assert.Throws<InvalidOperationException>(() => world.Apply(buffer));
        Assert.Throws<InvalidOperationException>(() => buffer.Create());

        buffer.Clear();
        Assert.Equal(0, buffer.Count);
        var again = buffer.Create();
        world.Apply(buffer);
        Assert.True(world.IsAlive(buffer.Resolve(again)));
        Assert.Equal(2, world.EntityCount);
    }

    [Case]
    public static void Resolve_and_deferred_handles_are_checked()
    {
        using var world = new World();
        var buffer = new CommandBuffer();
        var deferred = buffer.Create();
        var real = world.Create();

        Assert.Throws<InvalidOperationException>(() => buffer.Resolve(deferred));
        Assert.Throws<ArgumentException>(() => buffer.Add(new Entity(6), new Health { Value = 1 }));
        world.Apply(buffer);
        Assert.Throws<ArgumentException>(() => buffer.Resolve(real));
        Assert.Throws<StaleEntityException>(() => world.Destroy(deferred));
    }

    [Case]
    public static void Recorded_values_are_copied_when_recorded()
    {
        using var world = new World();
        var e = world.Create();
        var buffer = new CommandBuffer();
        var value = new Position { X = 1, Y = 1 };
        buffer.Add(e, value);
        value.X = 100;

        world.Apply(buffer);

        Assert.Equal(1, world.Get<Position>(e).X);
    }

    [Case]
    public static void A_buffer_grows_past_its_initial_capacity()
    {
        using var world = new World();
        var buffer = new CommandBuffer();
        var entities = new Entity[2000];
        for (var i = 0; i < entities.Length; i++)
        {
            entities[i] = buffer.Create();
            buffer.Add(entities[i], new Payload { A0 = i, A7 = i * 3 });
        }

        var result = world.Apply(buffer);

        Assert.Equal(4000, result.Applied);
        for (var i = 0; i < entities.Length; i++)
        {
            var real = buffer.Resolve(entities[i]);
            Assert.Equal(i, world.Get<Payload>(real).A0);
            Assert.Equal(i * 3, world.Get<Payload>(real).A7);
        }
    }
}
