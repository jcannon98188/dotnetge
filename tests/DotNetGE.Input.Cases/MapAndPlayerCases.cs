using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Input.Cases;

/// <summary>Action Maps (a stack of enabled maps, one of which may be exclusive) and Local Players (devices owned by slots) (ADR 0031).</summary>
public static class MapAndPlayerCases
{
    [Case]
    public static void Every_Action_Map_starts_active_in_catalog_order()
    {
        using var rig = new Rig();

        Assert.SequenceEqual(new[] { "Gameplay", "Menu" }, rig.Actions!.ActiveMaps);
        Assert.True(rig.Actions.IsMapActive("Gameplay") && rig.Actions.IsMapActive("Menu"));
    }

    [Case]
    public static void A_disabled_map_reads_neutral_and_hides_nothing_from_the_maps_below()
    {
        using var rig = new Rig();
        rig.Actions!.SetMapEnabled("Menu", false);

        rig.Step(0);
        rig.KeyDown(10, Keys.Enter);
        rig.PadConnect(10, 1);
        rig.PadButton(30, 1, 0, true);
        rig.Step(20, 3);

        Assert.Equal("...", Rig.Pattern(rig.Ticks, s => s.Confirm));
        Assert.Equal(".PH", Rig.Pattern(rig.Ticks, s => s.Jump), "Gameplay still gets the shared South button");
    }

    [Case]
    public static void A_request_to_change_the_stack_applies_at_the_start_of_the_next_Fixed_Update()
    {
        using var rig = new Rig();
        rig.Step(0);

        rig.Actions!.SetMapEnabled("Menu", false);
        Assert.True(rig.Actions.IsMapActive("Menu"), "nothing changes until a Fixed Update starts");
        rig.KeyDown(10, Keys.Enter);
        rig.Step(20);

        Assert.False(rig.Actions.IsMapActive("Menu"));
        Assert.Equal(".", Rig.Pattern(rig.Ticks, s => s.Confirm), "the Fixed Update that applied the request already read the map as disabled");
    }

    [Case]
    public static void An_exclusive_map_hides_the_controls_it_binds_from_the_maps_below_it()
    {
        using var rig = new Rig();
        rig.Actions!.PushMap("Menu", exclusive: true);

        rig.Step(0);
        rig.PadConnect(5, 1);
        rig.PadButton(10, 1, 0, true);
        rig.KeyDown(50, Keys.Space);
        rig.Step(20, 4);

        Assert.Equal("PHHH", Rig.Pattern(rig.Ticks, s => s.Confirm), "South is Menu.Confirm's");
        Assert.Equal("..PH", Rig.Pattern(rig.Ticks, s => s.Jump), "South no longer reaches Gameplay, but Space, which only Gameplay binds, still does");
    }

    [Case]
    public static void An_exclusive_map_takes_the_shared_control_away_from_Gameplay_until_it_is_popped()
    {
        const string bindings = """
            {
              "actions": {
                "Gameplay.Jump": [ { "id": "pad", "control": "pad:South" } ],
                "Menu.Confirm": [ { "id": "pad", "control": "pad:South" } ]
              }
            }
            """;
        using var rig = new Rig(bindings: bindings);

        rig.Step(0);
        rig.PadConnect(5, 1);
        rig.PadButton(10, 1, 0, true);
        rig.Step(20);
        Assert.Equal("P", Rig.Pattern(rig.Ticks, s => s.Jump));
        Assert.Equal("P", Rig.Pattern(rig.Ticks, s => s.Confirm), "both maps are active and neither hides the button");

        rig.Actions!.PushMap("Menu", exclusive: true);
        rig.Step(20);
        Assert.Equal("PR", Rig.Pattern(rig.Ticks, s => s.Jump), "Gameplay lost the button to the exclusive map: it reads as released");
        Assert.Equal("PH", Rig.Pattern(rig.Ticks, s => s.Confirm));

        rig.Actions.PopMap("Menu");
        rig.Step(20);
        Assert.Equal("PRP", Rig.Pattern(rig.Ticks, s => s.Jump), "with the exclusive map gone Gameplay sees the held button again, as a new press");
        Assert.Equal("PHR", Rig.Pattern(rig.Ticks, s => s.Confirm), "a popped map reads neutral");
    }

    [Case]
    public static void The_first_gamepad_joins_the_first_player_and_the_second_the_next_without_one()
    {
        using var rig = new Rig(o => o.Input = new InputOptions { MaxLocalPlayers = 2 });

        rig.Step(0);
        rig.PadConnect(5, 11, 100);
        rig.PadConnect(5, 12, 200);
        rig.PadButton(10, 11, 0, true);
        rig.PadButton(30, 12, 0, true);
        rig.Step(20, 3);

        Assert.Equal(2, rig.Input.PlayerCount);
        Assert.Equal(0, rig.Input.PlayerOf(InputDevice.KeyboardMouse));
        Assert.Equal(0, rig.Input.PlayerOf(InputDevice.Gamepad(11)));
        Assert.Equal(1, rig.Input.PlayerOf(InputDevice.Gamepad(12)));
        Assert.Equal("PHH", Rig.Pattern(rig.Ticks, s => s.Jump));
        Assert.Equal(".PH", Rig.Pattern(rig.SecondTicks, s => s.Jump), "the second pad is the second player's alone");
        Assert.SequenceEqual(new[] { PlayerChangeKind.Joined, PlayerChangeKind.Joined }, rig.Host.PlayerChanges.Select(c => c.Kind));
        Assert.SequenceEqual(new[] { 0, 1 }, rig.Host.PlayerChanges.Select(c => c.Player));
    }

    [Case]
    public static void A_gamepad_that_comes_back_reclaims_its_slot_by_identity_even_under_a_new_id()
    {
        using var rig = new Rig(o => o.Input = new InputOptions { MaxLocalPlayers = 2 });

        rig.Step(0);
        rig.PadConnect(5, 11, 100);
        rig.PadConnect(5, 12, 200);
        rig.Step(20);
        rig.PadDisconnect(30, 11);
        rig.Step(20);
        rig.PadConnect(50, 20, 300);
        rig.PadConnect(70, 21, 100);
        rig.Step(20, 2);

        Assert.Equal(0, rig.Input.PlayerOf(InputDevice.Gamepad(21)), "the pad with the first one's identity took its slot back");
        Assert.True(rig.Host.PlayerChanges.Any(c => c.Kind == PlayerChangeKind.Disconnected && c.Player == 0));
        Assert.True(rig.Host.PlayerChanges.Any(c => c.Kind == PlayerChangeKind.Reconnected && c.Player == 0 && c.Device == InputDevice.Gamepad(21)));
        Assert.False(rig.Input.Players[0].HasDisconnectedGamepad);
    }

    [Case]
    public static void With_join_by_press_nothing_is_assigned_until_a_button_is_pressed_and_that_press_is_not_the_Game_s()
    {
        using var rig = new Rig(o => o.Input = new InputOptions { MaxLocalPlayers = 2, JoinByPress = true });

        rig.Step(0);
        Assert.Equal(-1, rig.Input.PlayerOf(InputDevice.KeyboardMouse));
        rig.PadConnect(5, 11, 100);
        rig.PadButton(10, 11, 0, true);
        rig.PadButton(30, 11, 0, false);
        rig.PadButton(50, 11, 0, true);
        rig.PadButton(70, 11, 0, false);
        rig.Step(20, 4);

        Assert.Equal(0, rig.Input.PlayerOf(InputDevice.Gamepad(11)));
        Assert.Equal("..PR", Rig.Pattern(rig.Ticks, s => s.Jump), "the pressing that joined was spent on joining");
        Assert.Equal(PlayerChangeKind.Joined, rig.Host.PlayerChanges.Single().Kind);
    }

    [Case]
    public static void The_Game_can_assign_and_release_devices_itself()
    {
        using var rig = new Rig(o => o.Input = new InputOptions { MaxLocalPlayers = 2 });

        rig.Step(0);
        rig.PadConnect(5, 11, 100);
        rig.Step(20);
        rig.Input.AssignDevice(1, InputDevice.Gamepad(11));
        rig.Input.AssignDevice(1, InputDevice.KeyboardMouse);
        Assert.Equal(1, rig.Input.PlayerOf(InputDevice.Gamepad(11)));
        Assert.Equal(1, rig.Input.PlayerOf(InputDevice.KeyboardMouse));

        rig.KeyDown(30, Keys.Space);
        rig.Step(20, 2);
        Assert.Equal("..", Rig.Pattern(rig.Ticks.Skip(1), s => s.Jump), "the keyboard now belongs to the second player");
        Assert.Equal("PH", Rig.Pattern(rig.SecondTicks.Skip(1), s => s.Jump));

        Assert.True(rig.Input.ReleaseDevice(InputDevice.KeyboardMouse));
        Assert.Equal(-1, rig.Input.PlayerOf(InputDevice.KeyboardMouse));
        Assert.False(rig.Input.ReleaseDevice(InputDevice.KeyboardMouse));
        Assert.Throws<System.ArgumentException>(() => rig.Input.AssignDevice(0, InputDevice.Gamepad(99)));
    }
}
