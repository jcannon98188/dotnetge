using System;
using System.Buffers.Binary;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>Generated descriptors and Component storage in archetype chunks, through the World's public API.</summary>
public static class ComponentCases
{
    [Case]
    public static void Generated_descriptors_describe_size_name_and_tags()
    {
        Assert.Equal(8, Position.Descriptor.Size);
        Assert.Equal(1, Small.Descriptor.Size);
        Assert.Equal(64, Payload.Descriptor.Size);
        Assert.Equal("DotNetGE.Core.Cases.Position", Position.Descriptor.Name);
        Assert.False(Position.Descriptor.IsTag);
        Assert.True(Marker.Descriptor.IsTag);
        Assert.Equal(0, Marker.Descriptor.Size);
        Assert.NotEqual(Marker.Descriptor.StableId, Frozen.Descriptor.StableId);
        Assert.Equal(9, GeneratedComponents.All.Count);
    }

    [Case]
    public static void A_chunk_row_gives_the_bytes_of_one_Components_value_for_a_tool_that_decodes_them_by_field()
    {
        using var world = new World();
        var first = world.Create();
        world.Add(first, new Position { X = 3, Y = -4 });
        world.Add(first, new Velocity { Dx = 0.5f, Dy = -2f, Dz = 8f });
        var second = world.Create();
        world.Add(second, new Position { X = 700, Y = 9 });
        world.Add(second, new Velocity { Dx = 1.5f, Dy = 0f, Dz = 0f });
        var chunk = ChunkHolding(world, first);
        var row = 0;
        while (chunk.Entities[row] != second)
        {
            row++;
        }

        var position = chunk.GetRowBytes(Position.Descriptor, row);
        var velocity = chunk.GetRowBytes(Velocity.Descriptor, row);

        Assert.Equal(Position.Descriptor.Size, position.Length);
        Assert.Equal("X", Position.Descriptor.Fields[0].Name);
        Assert.Equal(700, BinaryPrimitives.ReadInt32LittleEndian(position[Position.Descriptor.Fields[0].Offset..]));
        Assert.Equal(9, BinaryPrimitives.ReadInt32LittleEndian(position[Position.Descriptor.Fields[1].Offset..]));
        Assert.Equal(Velocity.Descriptor.Size, velocity.Length);
        Assert.Equal(1.5f, BinaryPrimitives.ReadSingleLittleEndian(velocity[Velocity.Descriptor.Fields[0].Offset..]));
        var other = row == 0 ? 1 : 0;
        Assert.Equal(3, BinaryPrimitives.ReadInt32LittleEndian(chunk.GetRowBytes(Position.Descriptor, other)[Position.Descriptor.Fields[0].Offset..]), "the other row holds the other Entity's value");
        Assert.Throws<InvalidOperationException>(() => _ = chunk.GetRowBytes(Health.Descriptor, 0).Length);
        Assert.Throws<InvalidOperationException>(() => _ = chunk.GetRowBytes(Marker.Descriptor, 0).Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = chunk.GetRowBytes(Position.Descriptor, 2).Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = chunk.GetRowBytes(Position.Descriptor, -1).Length);
    }

    private static Chunk ChunkHolding(World world, Entity entity)
    {
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                if (archetype.GetChunk(c).Entities.Contains(entity))
                {
                    return archetype.GetChunk(c);
                }
            }
        }

        throw new InvalidOperationException("No chunk holds the Entity.");
    }

    [Case]
    public static void An_added_component_reads_back()
    {
        using var world = new World();
        var e = world.Create();
        world.Add(e, new Position { X = 3, Y = -4 });

        Assert.True(world.Has<Position>(e));
        Assert.False(world.Has<Health>(e));
        Assert.Equal(3, world.Get<Position>(e).X);
        Assert.Equal(-4, world.Get<Position>(e).Y);
    }

    [Case]
    public static void Adding_an_existing_component_overwrites_it()
    {
        using var world = new World();
        var e = world.Create();
        world.Add(e, new Health { Value = 10 });
        world.Add(e, new Health { Value = 99 });

        Assert.Equal(99, world.Get<Health>(e).Value);
    }

    [Case]
    public static void Get_returns_a_reference_that_writes_in_place()
    {
        using var world = new World();
        var e = world.Create();
        world.Add(e, new Position { X = 1, Y = 2 });

        world.Get<Position>(e).X += 40;

        Assert.Equal(41, world.Get<Position>(e).X);
        Assert.Equal(2, world.Get<Position>(e).Y);
    }

    [Case]
    public static void TryGet_reports_a_missing_component()
    {
        using var world = new World();
        var e = world.Create();
        world.Add(e, new Health { Value = 5 });

        Assert.True(world.TryGet(e, out Health health));
        Assert.Equal(5, health.Value);
        Assert.False(world.TryGet(e, out Position position));
        Assert.Equal(0, position.X);
    }

    [Case]
    public static void Getting_a_missing_component_throws()
    {
        using var world = new World();
        var e = world.Create();

        Assert.Throws<InvalidOperationException>(() => world.Get<Position>(e));
    }

    [Case]
    public static void Remove_reports_whether_the_component_was_there()
    {
        using var world = new World();
        var e = world.Create();
        world.Add(e, new Health { Value = 1 });

        Assert.True(world.Remove<Health>(e));
        Assert.False(world.Remove<Health>(e));
        Assert.False(world.Has<Health>(e));
    }

    [Case]
    public static void A_tag_is_present_without_data()
    {
        using var world = new World();
        var e = world.Create();
        world.Add<Marker>(e);

        Assert.True(world.Has<Marker>(e));
        Assert.False(world.Has<Frozen>(e));
        Assert.Throws<InvalidOperationException>(() => world.Get<Marker>(e));
        Assert.True(world.Remove<Marker>(e));
        Assert.False(world.Has<Marker>(e));
    }

    [Case]
    public static void Structural_changes_keep_every_other_component_and_entity_intact()
    {
        using var world = new World();
        var a = world.Create();
        var b = world.Create();
        var c = world.Create();
        foreach (var (entity, seed) in new[] { (a, 10), (b, 20), (c, 30) })
        {
            world.Add(entity, new Position { X = seed, Y = seed + 1 });
            world.Add(entity, new Health { Value = seed + 2 });
        }

        world.Add(b, new Velocity { Dx = 1, Dy = 2, Dz = 3 });
        world.Remove<Position>(a);
        world.Destroy(c);

        Assert.False(world.Has<Position>(a));
        Assert.Equal(12, world.Get<Health>(a).Value);
        Assert.Equal(20, world.Get<Position>(b).X);
        Assert.Equal(21, world.Get<Position>(b).Y);
        Assert.Equal(22, world.Get<Health>(b).Value);
        Assert.Equal(3f, world.Get<Velocity>(b).Dz);
        Assert.False(world.IsAlive(c));
    }

    [Case]
    public static void Many_entities_spill_across_chunks_and_survive_removals()
    {
        using var world = new World();
        const int count = 5000;
        var entities = new Entity[count];
        for (var i = 0; i < count; i++)
        {
            entities[i] = world.Create();
            world.Add(entities[i], new Payload { A0 = i, A7 = -i });
        }

        Assert.True(CountChunks(world) > 1, "5000 Payloads (64 bytes each) cannot fit one chunk");
        for (var i = 0; i < count; i += 2)
        {
            world.Destroy(entities[i]);
        }

        for (var i = 1; i < count; i += 2)
        {
            Assert.Equal(i, world.Get<Payload>(entities[i]).A0);
            Assert.Equal(-i, world.Get<Payload>(entities[i]).A7);
        }

        Assert.Equal(count / 2, world.EntityCount);
        Assert.Equal(count / 2, CountStoredEntities(world));
    }

    [Case]
    public static void Emptied_chunks_are_released_and_reusable()
    {
        using var world = new World();
        var entities = new Entity[3000];
        for (var i = 0; i < entities.Length; i++)
        {
            entities[i] = world.Create();
            world.Add(entities[i], new Payload { A0 = i });
        }

        foreach (var e in entities)
        {
            world.Destroy(e);
        }

        Assert.Equal(0, world.EntityCount);
        Assert.Equal(0, CountStoredEntities(world));
        var again = world.Create();
        world.Add(again, new Payload { A0 = 7 });
        Assert.Equal(7, world.Get<Payload>(again).A0);
    }

    [Case]
    public static void Chunk_columns_expose_the_stored_values_and_entities()
    {
        using var world = new World();
        var e1 = world.Create();
        var e2 = world.Create();
        world.Add(e1, new Health { Value = 11 });
        world.Add(e2, new Health { Value = 22 });

        var found = 0;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Health.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var column = chunk.GetColumn<Health>();
                Assert.Equal(chunk.Count, column.Length);
                for (var row = 0; row < chunk.Count; row++)
                {
                    var entity = chunk.Entities[row];
                    Assert.Equal(entity == e1 ? 11 : 22, column[row].Value);
                    found++;
                }
            }
        }

        Assert.Equal(2, found);
    }

    [Case]
    public static void Stale_handles_cannot_read_or_write_components()
    {
        using var world = new World();
        var old = world.Create();
        world.Add(old, new Health { Value = 1 });
        world.Destroy(old);
        var fresh = world.Create();
        world.Add(fresh, new Health { Value = 2 });

        Assert.False(world.Has<Health>(old));
        Assert.False(world.TryGet(old, out Health _));
        Assert.Throws<StaleEntityException>(() => world.Get<Health>(old));
        Assert.Throws<StaleEntityException>(() => world.Add(old, new Health { Value = 3 }));
        Assert.Throws<StaleEntityException>(() => world.Remove<Health>(old));
        Assert.Equal(2, world.Get<Health>(fresh).Value);
    }

    [Case]
    public static void A_chunk_an_archetype_emptied_is_reused_zeroed_and_the_spare_one_is_invisible()
    {
        using var world = new World();
        var list = new System.Collections.Generic.List<Entity>();
        var first = world.Create();
        world.Add(first, new Position { X = 1, Y = 1 });
        var archetype = world.GetArchetype(world.ArchetypeCount - 1);
        world.Destroy(first);
        for (var round = 0; round < 3; round++)
        {
            // Fill past two chunks with non-zero values, then retire all of them, so the chunks empty one by one and the last one emptied is kept as a spare.
            for (var i = 0; i < (archetype.Capacity * 2) + 3; i++)
            {
                var e = world.Create();
                world.Add(e, new Position { X = -1 - i, Y = -7 });
                list.Add(e);
            }

            Assert.Equal(3, archetype.ChunkCount);
            foreach (var e in list)
            {
                world.Destroy(e);
            }

            list.Clear();
            Assert.Equal(0, archetype.EntityCount);
            Assert.Equal(0, archetype.ChunkCount);

            // Refill a few rows with all-zero values: whatever the reused chunk holds past the Entity column was left by the last round, and must be zero.
            for (var i = 0; i < 5; i++)
            {
                var e = world.Create();
                world.Add(e, default(Position));
                list.Add(e);
            }

            Assert.Equal(5, archetype.EntityCount);
            Assert.Equal(1, archetype.ChunkCount);
            var chunk = archetype.GetChunk(0);
            Assert.Equal(5, chunk.Count);
            foreach (var b in chunk.Memory[(5 * sizeof(ulong))..])
            {
                if (b != 0)
                {
                    throw new InvalidOperationException($"round {round}: a byte past the used rows of a reused chunk is not zero");
                }
            }

            foreach (var e in list)
            {
                world.Destroy(e);
            }

            list.Clear();
        }
    }

    [Case]
    public static void Identical_operations_give_identical_chunk_bytes()
    {
        using var first = Build();
        using var second = Build();

        Assert.Equal(first.ArchetypeCount, second.ArchetypeCount);
        for (var a = 0; a < first.ArchetypeCount; a++)
        {
            var x = first.GetArchetype(a);
            var y = second.GetArchetype(a);
            Assert.Equal(x.ChunkCount, y.ChunkCount);
            for (var c = 0; c < x.ChunkCount; c++)
            {
                Assert.True(x.GetChunk(c).Memory.SequenceEqual(y.GetChunk(c).Memory), $"archetype {a} chunk {c} differs");
            }
        }

        static World Build()
        {
            var world = new World();
            var list = new Entity[200];
            for (var i = 0; i < list.Length; i++)
            {
                list[i] = world.Create();
                world.Add(list[i], new Position { X = i, Y = i * 2 });
                if (i % 3 == 0)
                {
                    world.Add(list[i], new Small { Value = (byte)i });
                }
            }

            for (var i = 0; i < list.Length; i += 5)
            {
                world.Destroy(list[i]);
            }

            return world;
        }
    }

    private static int CountChunks(World world)
    {
        var total = 0;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            total += world.GetArchetype(a).ChunkCount;
        }

        return total;
    }

    private static int CountStoredEntities(World world)
    {
        var total = 0;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                total += archetype.GetChunk(c).Count;
            }
        }

        return total;
    }
}
