using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>The World-owned Text Store (ADR 0018): immutable values behind 64-bit generational handles, freed by a reachability sweep.</summary>
public static class TextStoreCases
{
    [Case]
    public static void A_created_text_reads_back_with_its_spans()
    {
        using var world = new World();
        TextSpan[] spans = [new TextSpan(0, 2, 0xFF0000FF, 14f, 700, 0xABCDUL), new TextSpan(2, 3, 0x00FF00FF, 0f, 0, 0UL)];

        var plain = world.Text.Create("hello");
        var styled = world.Text.Create("héllo wörld", spans);

        Assert.Equal("hello", world.Text.Get(plain).Text);
        Assert.Equal(0, world.Text.Get(plain).Spans.Length);
        var read = world.Text.Get(styled);
        Assert.Equal("héllo wörld", read.Text);
        Assert.Equal(2, read.Spans.Length);
        Assert.Equal(spans[0], read.Spans[0]);
        Assert.Equal(spans[1], read.Spans[1]);
        Assert.Equal(2, world.Text.Count);
    }

    [Case]
    public static void The_default_handle_means_no_text_and_is_never_valid()
    {
        using var world = new World();
        world.Text.Create("first");

        var none = default(TextHandle);
        Assert.True(none.IsNone, "default(TextHandle) must mean no text");
        Assert.False(world.Text.IsValid(none), "no text must not be a valid handle");
        Assert.False(world.Text.TryGet(none, out _), "no text must not read");
        Assert.Throws<StaleTextHandleException>(() => world.Text.Get(none));
    }

    [Case]
    public static void A_handle_is_one_32_bit_slot_index_and_one_32_bit_generation()
    {
        using var world = new World();
        var first = world.Text.Create("a");
        var second = world.Text.Create("b");

        Assert.Equal(first.Value & 0xFFFFFFFFUL, (ulong)first.Index);
        Assert.Equal(first.Value >> 32, (ulong)first.Generation);
        Assert.NotEqual(first.Index, second.Index);
        Assert.True(first.Generation != 0, "generation 0 is reserved so that default means no text");
        Assert.Equal(8, System.Runtime.CompilerServices.Unsafe.SizeOf<TextHandle>());
    }

    [Case]
    public static void A_text_value_never_changes_once_stored()
    {
        using var world = new World();
        TextSpan[] spans = [new TextSpan(0, 1, 1, 1f, 1, 1UL)];
        var handle = world.Text.Create("abc", spans);

        spans[0] = new TextSpan(9, 9, 9, 9f, 9, 9UL);

        Assert.Equal(new TextSpan(0, 1, 1, 1f, 1, 1UL), world.Text.Get(handle).Spans[0]);
    }

    [Case]
    public static void A_span_outside_its_text_is_refused()
    {
        using var world = new World();

        Assert.Throws<System.ArgumentException>(() => world.Text.Create("abc", [new TextSpan(2, 5, 0, 0f, 0, 0UL)]));
        Assert.Throws<System.ArgumentException>(() => world.Text.Create("abc", [new TextSpan(-1, 1, 0, 0f, 0, 0UL)]));
    }
}
