using System.Numerics;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Input.Cases;

/// <summary>Actions injected by a System, the path remote input from the network and on-screen controls feed Actions through (ADR 0031).</summary>
public static class InjectionCases
{
    /// <summary>What a networking System would do in the Input Phase of each Frame for remote player 1: hold Jump from the 3rd Frame to the 5th, tap Fire in the 2nd and steer.</summary>
    private static void Remote(TestGame game)
    {
        var actions = game.Actions!;
        switch (game.InputPhases)
        {
            case 2:
                actions.InjectTap(Gameplay.Fire, 1);
                break;
            case 3:
                actions.Inject(Gameplay.Jump, true, 1);
                actions.Inject(Gameplay.Move, new Vector2(0.5f, -0.5f), 1);
                actions.Inject(Gameplay.Throttle, 0.25f, 1);
                break;
            case 6:
                actions.ClearInjected(1);
                break;
        }
    }

    [Case]
    public static void An_injected_button_is_held_and_pressed_once_for_a_remote_player_like_a_device_would_be()
    {
        using var rig = new Rig(players: 2);
        rig.Host.InputPhaseWork = Remote;

        rig.Step(0);
        rig.Step(20, 7);

        // Fixed Updates at 20 ... 140 ms are those of Frames 2 to 8. Jump is injected in Frame 3 and cleared in Frame 6.
        Assert.Equal(".PHHR..", Rig.Pattern(rig.SecondTicks, s => s.Jump));
        Assert.Equal(".......", Rig.Pattern(rig.Ticks, s => s.Jump), "the local player is not the remote one");
    }

    [Case]
    public static void An_injected_tap_is_one_press_and_release_in_one_Fixed_Update()
    {
        using var rig = new Rig(players: 2);
        rig.Host.InputPhaseWork = Remote;

        rig.Step(0);
        rig.Step(20, 7);

        Assert.Equal("T......", Rig.Pattern(rig.SecondTicks, s => s.Fire));
        Assert.False(rig.SecondTicks[0].Fire.Held);
    }

    [Case]
    public static void Injected_axes_read_as_the_value_until_cleared()
    {
        using var rig = new Rig(players: 2);
        rig.Host.InputPhaseWork = Remote;

        rig.Step(0);
        rig.Step(20, 7);

        Assert.Equal(Vector2.Zero, rig.SecondTicks[0].Move);
        Assert.Equal(new Vector2(0.5f, -0.5f), rig.SecondTicks[1].Move);
        Assert.Equal(new Vector2(0.5f, -0.5f), rig.SecondTicks[3].Move);
        Assert.Equal(Vector2.Zero, rig.SecondTicks[4].Move);
        Assert.Equal(0.25f, rig.SecondTicks[2].Throttle);
        Assert.Equal(0f, rig.SecondTicks[5].Throttle);
    }

    [Case]
    public static void An_injected_value_is_combined_with_what_the_devices_do_the_larger_axis_and_either_button_wins()
    {
        using var rig = new Rig();
        rig.Host.InputPhaseWork = game =>
        {
            game.Actions!.Inject(Gameplay.Move, new Vector2(0.5f, 0f));
            game.Actions.Inject(Gameplay.Jump, true);
        };

        rig.Step(0);
        rig.KeyDown(30, Keys.D);
        rig.KeyDown(30, Keys.Space);
        rig.KeyUp(70, Keys.D);
        rig.KeyUp(70, Keys.Space);
        rig.Step(20, 5);

        Assert.Equal(new Vector2(0.5f, 0f), rig.Ticks[0].Move);
        Assert.Equal(new Vector2(1f, 0f), rig.Ticks[1].Move, "the key is the longer vector");
        Assert.Equal(new Vector2(0.5f, 0f), rig.Ticks[3].Move, "back to the injected one");
        Assert.Equal("PHHHH", Rig.Pattern(rig.Ticks, s => s.Jump), "held by the injection throughout; the key adds no new press");
    }

    [Case]
    public static void Clearing_the_injection_hands_the_Action_back_to_the_devices_at_the_next_Fixed_Update()
    {
        using var rig = new Rig();
        rig.Step(0);
        rig.Actions!.Inject(Gameplay.Jump, true);
        rig.Step(20, 2);
        rig.Actions.ClearInjected();
        rig.Step(20, 2);

        Assert.Equal("PHR.", Rig.Pattern(rig.Ticks, s => s.Jump));
    }

    [Case]
    public static void An_injection_is_visible_to_the_Variable_Update_too()
    {
        using var rig = new Rig();
        rig.Step(0);
        rig.Actions!.Inject(Gameplay.Jump, true);
        rig.Step(20, 2);

        Assert.Equal(".PH", Rig.Pattern(rig.Frames, s => s.Jump));
    }

    [Case]
    public static void An_injection_for_a_player_or_Action_that_does_not_exist_is_an_error()
    {
        using var rig = new Rig();

        Assert.Throws<System.ArgumentOutOfRangeException>(() => rig.Actions!.Inject(Gameplay.Jump, true, 1));
        Assert.Throws<System.ArgumentOutOfRangeException>(() => rig.Actions!.Inject(Gameplay.Jump, true, -1));
    }

    [Case]
    public static void Injected_input_replays_from_a_Recording_like_any_other()
    {
        using var rig = new Rig(players: 2);
        rig.Host.InputPhaseWork = Remote;
        rig.Step(0);
        rig.KeyDown(30, Keys.Space);
        rig.KeyUp(70, Keys.Space);
        rig.Step(20, 8);
        var recording = rig.Record();

        TestGame? replayed = null;
        var result = RecordingReplayer.Replay(
            recording,
            options =>
            {
                replayed = new TestGame(options, players: 2) { InputPhaseWork = Remote };
                return replayed.Game;
            },
            GeneratedComponents.All);
        using var _ = replayed!.Game;

        Assert.True(result.Succeeded, result.Mismatch?.Detail);
        Assert.SequenceEqual(rig.SecondTicks, replayed.SecondTicks);
        Assert.SequenceEqual(rig.Ticks, replayed.Ticks);
        Assert.Equal(".PHHR...", Rig.Pattern(replayed.SecondTicks, s => s.Jump));
    }
}
