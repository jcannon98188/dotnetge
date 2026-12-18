using DotNetGE.Testing.Cases;

namespace Stress2D.Cases;

/// <summary>
/// The ladder and the target (ADR 0044). The oracle is the ticket's wording and the baseline of <c>docs/engine/performance.md</c>: a target that is stated (sprites, Particles and bodies at a frame time), set from what the
/// engine measured and low enough to leave the demo's own Systems room, and a ladder that scales the load up in steps until it passes the target.
/// </summary>
public static class LadderCases
{
    [Case]
    public static void The_target_is_fifty_thousand_sprites_and_thirty_two_thousand_Particles_and_a_thousand_bodies_at_sixty_hertz()
    {
        var target = StressLadder.Target;

        Assert.Equal(50_000, target.Sprites);
        Assert.Equal(32_768, target.Particles);
        Assert.Equal(1_000, target.Bodies);
        Assert.Near(1000.0 / 60.0, target.BudgetMs, 1e-9);
    }

    [Case]
    public static void The_target_is_set_from_the_baseline_and_leaves_room_for_the_demo_itself()
    {
        // The baseline of docs/engine/performance.md on the RTX 2060 SUPER over Vulkan: a whole frame of 50,000 sprites is 9.834 ms (merged batcher), the Particle scenes are 0.06 to 0.15 ms
        // and 1,000 physics bodies take 1.25 ms. Their sum is what the engine itself costs at the target; the target must not eat the whole budget, or the demo's Systems and counter could not fit.
        const double Sprites50kMs = 9.834;
        const double ParticlesMs = 0.15;
        const double Bodies1kMs = 1.25;
        var engineMs = Sprites50kMs + ParticlesMs + Bodies1kMs;

        Assert.True(engineMs < StressLadder.Target.BudgetMs, "the baseline's own cost at the target fits the budget: " + engineMs);
        Assert.True(engineMs > StressLadder.Target.BudgetMs * 0.5, "and the target is not trivially easy: it is more than half the budget");
        Assert.True(StressLadder.Target.BudgetMs - engineMs > 3.0, "at least three milliseconds are left for the demo's own Systems and its counter");
    }

    [Case]
    public static void The_ladder_climbs_in_sprites_at_every_step_and_never_falls_in_the_other_loads()
    {
        var steps = StressLadder.Default;

        Assert.Equal(10, steps.Count);
        for (var i = 1; i < steps.Count; i++)
        {
            Assert.True(steps[i].Sprites > steps[i - 1].Sprites, "sprites climb at step " + (i + 1));
            Assert.True(steps[i].Particles >= steps[i - 1].Particles, "Particles do not fall at step " + (i + 1));
            Assert.True(steps[i].Bodies >= steps[i - 1].Bodies, "bodies do not fall at step " + (i + 1));
        }

        // The Particle pool and the arena the pile fills are what they are: the first eight steps climb in every load together, and the last two go on in sprites alone.
        for (var i = 1; i < 8; i++)
        {
            Assert.True(steps[i].Particles > steps[i - 1].Particles, "Particles climb at step " + (i + 1));
            Assert.True(steps[i].Bodies > steps[i - 1].Bodies, "bodies climb at step " + (i + 1));
        }
    }

    [Case]
    public static void The_ladder_starts_well_under_the_target_and_ends_well_over_it()
    {
        var steps = StressLadder.Default;
        var target = StressLadder.Target;

        Assert.True(steps[0].Sprites * 10 <= target.Sprites, "the first step is at most a tenth of the target's sprites");
        Assert.True(steps[^1].Sprites >= target.Sprites * 4, "the last step is at least four times the target's sprites, so a budget that breaks is seen to break even on a machine that carries the target with room to spare");
        Assert.True(steps[^1].Particles >= target.Particles * 2, "and twice its Particles");
        Assert.True(steps[^1].Bodies >= target.Bodies * 2, "and twice its bodies");
    }

    [Case]
    public static void Exactly_one_step_is_the_first_to_carry_the_target_and_it_is_the_sixth()
    {
        var steps = StressLadder.Default;
        var first = -1;
        for (var i = 0; i < steps.Count; i++)
        {
            if (StressLadder.Target.IsCarriedBy(steps[i]))
            {
                first = i;
                break;
            }
        }

        Assert.Equal(5, first);
        Assert.Equal(StressLadder.Target.Sprites, steps[5].Sprites);
        Assert.Equal(StressLadder.Target.Particles, steps[5].Particles);
        Assert.Equal(StressLadder.Target.Bodies, steps[5].Bodies);
    }

    [Case]
    public static void A_step_that_is_short_of_the_target_in_any_one_kind_does_not_carry_it()
    {
        var target = StressLadder.Target;

        Assert.False(target.IsCarriedBy(new StressStep(target.Sprites - 1, target.Particles, target.Bodies)));
        Assert.False(target.IsCarriedBy(new StressStep(target.Sprites, target.Particles - 1, target.Bodies)));
        Assert.False(target.IsCarriedBy(new StressStep(target.Sprites, target.Particles, target.Bodies - 1)));
        Assert.True(target.IsCarriedBy(new StressStep(target.Sprites, target.Particles, target.Bodies)));
    }

    [Case]
    public static void Every_step_runs_a_whole_number_of_Emitters_within_the_pool()
    {
        foreach (var step in StressLadder.Default)
        {
            Assert.Equal(0, step.Particles % StressLadder.ParticlesPerEmitter, "a whole number of Emitters at " + step.Particles + " Particles");
            Assert.Equal(step.Particles / StressLadder.ParticlesPerEmitter, step.Emitters);
            Assert.True(step.Emitters <= StressLadder.MaxEmitters, "no more Emitters than the pool has: " + step.Emitters);
        }

        Assert.Equal(StressLadder.MaxEmitters, StressLadder.Default[^1].Emitters);
        Assert.Equal(16, StressLadder.Target.Particles / StressLadder.ParticlesPerEmitter);
    }

    [Case]
    public static void At_clamps_to_the_ends_of_the_ladder()
    {
        var steps = StressLadder.Default;

        Assert.Equal(steps[0], StressLadder.At(steps, -3));
        Assert.Equal(steps[3], StressLadder.At(steps, 3));
        Assert.Equal(steps[^1], StressLadder.At(steps, 99));
    }

    [Case]
    public static void The_scripted_ladder_is_small_enough_for_a_Case_and_still_has_three_steps_that_climb()
    {
        var steps = StressLadder.Scripted;

        Assert.Equal(3, steps.Count);
        Assert.True(steps[^1].Sprites <= 500 && steps[^1].Bodies <= 50, "small enough to step through in a moment");
        Assert.True(steps[1].Sprites > steps[0].Sprites && steps[2].Sprites > steps[1].Sprites);
        Assert.True(steps[1].Bodies > steps[0].Bodies && steps[2].Bodies > steps[1].Bodies);
        Assert.Equal(0, steps[0].Particles);
        Assert.False(StressLadder.Target.IsCarriedBy(steps[^1]), "it never carries the target");
    }
}
