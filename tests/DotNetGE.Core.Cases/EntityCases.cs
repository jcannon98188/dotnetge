using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>Entity handles and the World's entity lifetime: handles are unique, and a stale handle is detected, never aliased.</summary>
public static class EntityCases
{
    [Case]
    public static void Created_entities_are_alive_and_distinct()
    {
        using var world = new World();
        var a = world.Create();
        var b = world.Create();

        Assert.True(world.IsAlive(a));
        Assert.True(world.IsAlive(b));
        Assert.NotEqual(a, b);
        Assert.Equal(2, world.EntityCount);
    }

    [Case]
    public static void The_default_handle_is_the_null_entity_and_is_never_alive()
    {
        using var world = new World();
        world.Create();

        Assert.True(default(Entity).IsNull);
        Assert.False(world.IsAlive(default));
    }

    [Case]
    public static void A_destroyed_entity_is_not_alive()
    {
        using var world = new World();
        var a = world.Create();
        world.Destroy(a);

        Assert.False(world.IsAlive(a));
        Assert.Equal(0, world.EntityCount);
    }

    [Case]
    public static void A_stale_handle_is_not_aliased_to_the_entity_that_reuses_its_slot()
    {
        using var world = new World();
        var old = world.Create();
        world.Destroy(old);
        var fresh = world.Create();

        Assert.Equal(old.Index, fresh.Index);
        Assert.NotEqual(old.Generation, fresh.Generation);
        Assert.NotEqual(old, fresh);
        Assert.False(world.IsAlive(old));
        Assert.True(world.IsAlive(fresh));
    }

    [Case]
    public static void Using_a_stale_handle_throws_and_changes_nothing()
    {
        using var world = new World();
        var old = world.Create();
        world.Destroy(old);
        var fresh = world.Create();

        var e = Assert.Throws<StaleEntityException>(() => world.Destroy(old));
        Assert.Equal(old, e.Entity);
        Assert.True(world.IsAlive(fresh));
        Assert.Equal(1, world.EntityCount);
    }

    [Case]
    public static void The_null_entity_and_handles_the_world_never_issued_are_stale()
    {
        using var world = new World();
        world.Create();
        var neverIssued = new Entity(0x0000_0001_0000_0099);
        var wrongGeneration = new Entity(0x0000_0007_0000_0001);

        Assert.Throws<StaleEntityException>(() => world.Destroy(default));
        Assert.Throws<StaleEntityException>(() => world.Destroy(neverIssued));
        Assert.Throws<StaleEntityException>(() => world.Destroy(wrongGeneration));
        Assert.False(world.IsAlive(neverIssued));
        Assert.Equal(1, world.EntityCount);
    }

    [Case]
    public static void A_handle_is_one_64_bit_value_of_index_and_generation()
    {
        using var world = new World();
        var a = world.Create();

        Assert.Equal(a.Value, ((ulong)a.Generation << 32) | a.Index);
        Assert.Equal(8, System.Runtime.CompilerServices.Unsafe.SizeOf<Entity>());
        Assert.True(a.Generation != 0, "generation 0 is reserved for handles that are not yet created");
    }
}
