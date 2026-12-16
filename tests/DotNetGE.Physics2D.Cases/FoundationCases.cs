using DotNetGE.Physics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Physics2D.Cases;

/// <summary>The shared physics foundation (ADR 0019): collision filtering, material mixing and the published System Set names.</summary>
public static class FoundationCases
{
    [Case]
    public static void Filters_collide_when_each_category_is_in_the_others_mask()
    {
        var a = new CollisionFilter(categories: 0b0001, mask: 0b0110);
        var b = new CollisionFilter(categories: 0b0010, mask: 0b0001);
        var c = new CollisionFilter(categories: 0b0100, mask: 0b1000);

        Assert.True(a.ShouldCollide(b), "a wants b's category and b wants a's");
        Assert.True(b.ShouldCollide(a), "the test is symmetric");
        Assert.False(a.ShouldCollide(c), "c is in a's mask but a is not in c's");
        Assert.True(CollisionFilter.Default.ShouldCollide(CollisionFilter.Default), "the default filter collides with itself");
    }

    [Case]
    public static void A_non_zero_group_overrides_the_masks()
    {
        var friendly = new CollisionFilter(categories: 1, mask: 0, group: 3);
        var friendlyToo = new CollisionFilter(categories: 2, mask: 0, group: 3);
        var hostile = new CollisionFilter(categories: 1, mask: ulong.MaxValue, group: -3);
        var hostileToo = new CollisionFilter(categories: 1, mask: ulong.MaxValue, group: -3);

        Assert.True(friendly.ShouldCollide(friendlyToo), "a shared positive group always collides, whatever the masks say");
        Assert.False(hostile.ShouldCollide(hostileToo), "a shared negative group never collides, whatever the masks say");
        Assert.True(hostile.ShouldCollide(friendly) == false, "different groups fall back to the masks (friendly has an empty mask)");
    }

    [Case]
    public static void Materials_mix_friction_by_geometric_mean_and_restitution_by_maximum()
    {
        var a = new PhysicsMaterial(friction: 0.4f, restitution: 0.1f);
        var b = new PhysicsMaterial(friction: 0.9f, restitution: 0.6f);

        Assert.Near(0.6f, PhysicsMaterial.MixFriction(a, b), 1e-6f);
        Assert.Near(0.6f, PhysicsMaterial.MixRestitution(a, b), 0f);
        Assert.Equal(PhysicsMaterial.MixFriction(a, b), PhysicsMaterial.MixFriction(b, a), "mixing is symmetric");
    }

    [Case]
    public static void The_published_System_Set_names_are_stable_strings()
    {
        Assert.Equal("Physics2D.Step", PhysicsSystemSets.Step2D);
        Assert.Equal("Physics3D.Step", PhysicsSystemSets.Step3D);
    }
}
