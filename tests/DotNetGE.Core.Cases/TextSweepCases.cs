using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>The reachability sweep of the Text Store (ADR 0018): handles found in the World's unmanaged data are kept, the rest are freed and go stale.</summary>
public static class TextSweepCases
{
    [Case]
    public static void The_generated_descriptor_locates_every_TextHandle_field()
    {
        Assert.True(Label.Descriptor.TextHandleOffsets.Length == 1, "Label holds one text");
        Assert.True(Panel.Descriptor.TextHandleOffsets.Length == 2, "Panel holds two texts");
        Assert.True(Position.Descriptor.TextHandleOffsets.IsEmpty, "a Component without text has no offsets");

        // The offsets must point at the bytes the handles really occupy, whatever padding the runtime chose.
        var panel = new Panel { Id = 1 };
        panel.Heading.Title = new TextHandle(0x1111_2222_3333_4444UL);
        panel.Body = new TextHandle(0x5555_6666_7777_8888UL);
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(new System.ReadOnlySpan<Panel>(in panel));
        foreach (var offset in Panel.Descriptor.TextHandleOffsets)
        {
            var found = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset, 8));
            Assert.True(found == 0x1111_2222_3333_4444UL || found == 0x5555_6666_7777_8888UL, $"offset {offset} does not point at a TextHandle");
        }
    }

    [Case]
    public static void A_text_a_Component_refers_to_survives_the_sweep_and_one_nothing_refers_to_does_not()
    {
        using var world = new World();
        var kept = world.Text.Create("kept");
        var lost = world.Text.Create("lost");
        var entity = world.Create();
        world.Add(entity, new Label { Text = kept });

        var freed = world.SweepText();

        Assert.Equal(1, freed);
        Assert.Equal("kept", world.Text.Get(kept).Text);
        Assert.True(world.Text.IsValid(kept), "a referenced text was freed");
        Assert.False(world.Text.IsValid(lost), "an unreferenced text survived the sweep");
        Assert.Equal(1, world.Text.Count);
    }

    [Case]
    public static void A_stale_handle_is_detected_after_the_sweep_and_never_reads_the_text_that_reuses_its_slot()
    {
        using var world = new World();
        var old = world.Text.Create("old");
        world.SweepText();

        var replacement = world.Text.Create("new");

        Assert.Equal(old.Index, replacement.Index);
        Assert.True(replacement.Generation != old.Generation, "a freed slot must bump its generation");
        Assert.False(world.Text.IsValid(old), "the stale handle must not be valid");
        Assert.Throws<StaleTextHandleException>(() => world.Text.Get(old));
        Assert.False(world.Text.TryGet(old, out _), "the stale handle must not read");
        Assert.Equal("new", world.Text.Get(replacement).Text);
    }

    [Case]
    public static void A_handle_from_another_World_is_not_valid_here()
    {
        using var first = new World();
        using var second = new World();
        var handle = first.Text.Create("mine");

        Assert.False(second.Text.IsValid(handle), "a handle belongs to one World");
        second.Text.Create("a different text in the same slot");
        Assert.Throws<StaleTextHandleException>(() => second.Text.Get(new TextHandle(0x0000_0001_FFFF_FFFFUL)));
    }

    [Case]
    public static void Destroying_an_Entity_or_removing_a_Component_lets_its_text_go_at_the_next_sweep()
    {
        using var world = new World();
        var a = world.Text.Create("a");
        var b = world.Text.Create("b");
        var first = world.Create();
        var second = world.Create();
        world.Add(first, new Label { Text = a });
        world.Add(second, new Label { Text = b });

        Assert.Equal(0, world.SweepText());
        world.Destroy(first);
        Assert.Equal(1, world.SweepText());
        Assert.False(world.Text.IsValid(a));
        Assert.True(world.Text.IsValid(b));

        world.Remove<Label>(second);
        Assert.Equal(1, world.SweepText());
        Assert.False(world.Text.IsValid(b));
    }

    [Case]
    public static void Entities_that_share_a_text_keep_it_alive_until_the_last_one_lets_go()
    {
        using var world = new World();
        var shared = world.Text.Create("shared");
        var first = world.Create();
        var second = world.Create();
        world.Add(first, new Label { Text = shared });
        world.Add(second, new Label { Text = shared });

        world.Destroy(first);
        world.SweepText();
        Assert.True(world.Text.IsValid(shared), "a copy still refers to the text");

        world.Destroy(second);
        world.SweepText();
        Assert.False(world.Text.IsValid(shared));
    }

    [Case]
    public static void Texts_in_nested_and_private_fields_are_roots_too()
    {
        using var world = new World();
        var title = world.Text.Create("title");
        var body = world.Text.Create("body");
        var orphan = world.Text.Create("orphan");
        var entity = world.Create();
        var panel = new Panel { Id = 7 };
        panel.Heading.Title = title;
        panel.Body = body;
        world.Add(entity, panel);

        world.SweepText();

        Assert.True(world.Text.IsValid(title), "the text in a nested struct was freed");
        Assert.True(world.Text.IsValid(body), "the text in a private field was freed");
        Assert.False(world.Text.IsValid(orphan));
    }

    [Case]
    public static void A_text_only_a_pending_Command_Buffer_refers_to_is_kept()
    {
        using var world = new World();
        var queued = world.Text.Create("queued");
        var dropped = world.Text.Create("dropped");
        var commands = new CommandBuffer();
        var entity = commands.Create();
        commands.Add(entity, new Label { Text = queued });

        world.SweepText(commands);

        Assert.True(world.Text.IsValid(queued), "a Command Buffer that is not applied yet is a root");
        Assert.False(world.Text.IsValid(dropped));
        world.Apply(commands);
        Assert.Equal("queued", world.Text.Get(world.GetArchetype(1).GetChunk(0).GetColumn<Label>()[0].Text).Text);
    }

    [Case]
    public static void Changing_a_text_is_a_new_value_and_the_old_one_is_freed_when_nothing_refers_to_it()
    {
        using var world = new World();
        var entity = world.Create();
        world.Add(entity, new Label { Text = world.Text.Create("v1") });
        var first = world.Get<Label>(entity).Text;

        world.Get<Label>(entity).Text = world.Text.Create("v2");
        world.SweepText();

        Assert.False(world.Text.IsValid(first), "the replaced value must be freed");
        Assert.Equal("v2", world.Text.Get(world.Get<Label>(entity).Text).Text);
        Assert.Equal(1, world.Text.Count);
    }

    [Case]
    public static void The_sweep_is_triggered_by_a_count_of_allocations_not_by_time()
    {
        using var world = new World();
        world.Text.SweepThreshold = 3;

        world.Text.Create("1");
        world.Text.Create("2");
        Assert.False(world.Text.IsSweepDue, "two allocations are below the threshold of three");
        world.Text.Create("3");
        Assert.True(world.Text.IsSweepDue, "three allocations reach the threshold");

        world.SweepText();
        Assert.False(world.Text.IsSweepDue, "a sweep restarts the count");
        Assert.Equal(0, world.Text.AllocationsSinceSweep);
        Assert.Throws<System.ArgumentOutOfRangeException>(() => world.Text.SweepThreshold = 0);
    }

    [Case]
    public static void Freed_slots_are_reused_in_a_fixed_order_so_handle_bits_are_deterministic()
    {
        static ulong[] Run()
        {
            using var world = new World();
            var handles = new TextHandle[6];
            for (var i = 0; i < handles.Length; i++)
            {
                handles[i] = world.Text.Create("t" + i);
            }

            var entity = world.Create();
            world.Add(entity, new Label { Text = handles[3] });
            world.SweepText();
            return [world.Text.Create("x").Value, world.Text.Create("y").Value, world.Text.Create("z").Value];
        }

        Assert.SequenceEqual(Run(), Run());
    }
}
