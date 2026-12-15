using System;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>The Game sweeps each World's Text Store at the Frame boundary once enough texts were created (ADR 0018).</summary>
public static class TextFrameCases
{
    [Case]
    public static void The_Game_sweeps_a_World_s_texts_at_the_Frame_boundary_once_the_count_is_reached()
    {
        using var game = new Game([]);
        var world = game.World;
        world.Text.SweepThreshold = 3;
        var entity = world.Create();
        var kept = world.Text.Create("kept");
        world.Add(entity, new Label { Text = kept });
        var dropped = world.Text.Create("dropped");

        var surface = new SurfaceDescription(64, 64);
        game.Frame(new FrameRequest(TimeSpan.Zero, surface), InputBatch.Empty);
        Assert.True(world.Text.IsValid(dropped), "two creations are below the threshold of three, so no sweep ran");

        world.Text.Create("one more");
        Assert.True(world.Text.IsSweepDue);
        game.Frame(new FrameRequest(TimeSpan.FromMilliseconds(16), surface), InputBatch.Empty);

        Assert.False(world.Text.IsValid(dropped));
        Assert.False(world.Text.IsSweepDue);
        Assert.True(world.Text.IsValid(kept));
        Assert.Equal("kept", world.Text.Get(world.Get<Label>(entity).Text).Text);
        Assert.Equal(1, world.Text.Count);
    }

    [Case]
    public static void A_Game_sweeps_each_of_its_Worlds_on_its_own_count()
    {
        using var game = new Game([]);
        var other = game.AddWorld([]);
        game.World.Text.SweepThreshold = 1;
        other.Text.SweepThreshold = 100;
        var first = game.World.Text.Create("a");
        var second = other.Text.Create("b");

        game.Frame(new FrameRequest(TimeSpan.Zero, new SurfaceDescription(64, 64)), InputBatch.Empty);

        Assert.False(game.World.Text.IsValid(first));
        Assert.True(other.Text.IsValid(second));
    }
}
