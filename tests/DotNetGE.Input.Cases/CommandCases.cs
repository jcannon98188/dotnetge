using System;
using System.Linq;
using System.Numerics;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Input.Cases;

/// <summary>The Platform Commands the Input Service issues: rumble and pointer lock (ADR 0031).</summary>
public static class CommandCases
{
    [Case]
    public static void Rumble_is_a_Platform_Command_for_the_gamepad_of_the_player_with_the_strengths_and_the_duration()
    {
        using var rig = new Rig();
        rig.Step(0);
        rig.PadConnect(5, 4, 1);
        rig.Step(20);

        rig.Input.Rumble(0, 1f, 0f, TimeSpan.FromMilliseconds(250));
        rig.Step(20);

        var rumble = rig.CommandsOf(PlatformCommandKind.Rumble).Single();
        Assert.Equal(4, rumble.Id);
        Assert.SequenceEqual(new byte[] { 0xFF, 0xFF, 0x00, 0x00, 0xFA, 0x00, 0x00, 0x00 }, rumble.Data.ToArray());
    }

    [Case]
    public static void Strengths_are_clamped_to_the_range_and_stopping_is_a_rumble_of_nothing()
    {
        using var rig = new Rig();
        rig.Step(0);
        rig.PadConnect(5, 4, 1);
        rig.Step(20);

        rig.Input.Rumble(0, 3f, -1f, TimeSpan.FromSeconds(1));
        rig.Input.StopRumble(0);
        rig.Step(20);

        var commands = rig.CommandsOf(PlatformCommandKind.Rumble);
        Assert.SequenceEqual(new byte[] { 0xFF, 0xFF, 0x00, 0x00, 0xE8, 0x03, 0x00, 0x00 }, commands[0].Data.ToArray());
        Assert.SequenceEqual(new byte[8], commands[1].Data.ToArray());
    }

    [Case]
    public static void A_player_with_two_gamepads_rumbles_both_and_one_without_rumbles_nothing()
    {
        using var rig = new Rig(o => o.Input = new InputOptions { MaxLocalPlayers = 2 });
        rig.Step(0);
        rig.Step(20);
        rig.Input.Rumble(0, 1f, 1f, TimeSpan.FromMilliseconds(10));
        rig.Step(20);
        Assert.Equal(0, rig.CommandsOf(PlatformCommandKind.Rumble).Count, "no gamepad, no rumble");

        rig.PadConnect(50, 4, 1);
        rig.PadConnect(50, 8, 2);
        rig.Step(20);
        rig.Input.AssignDevice(0, InputDevice.Gamepad(8));
        rig.Input.Rumble(0, 1f, 1f, TimeSpan.FromMilliseconds(10));
        rig.Input.Rumble(1, 1f, 1f, TimeSpan.FromMilliseconds(10));
        rig.Step(20);

        Assert.SequenceEqual(new[] { 4, 8 }, rig.CommandsOf(PlatformCommandKind.Rumble).Select(c => c.Id).Order());
    }

    [Case]
    public static void A_disconnected_gamepad_is_not_rumbled()
    {
        using var rig = new Rig();
        rig.Step(0);
        rig.PadConnect(5, 4, 1);
        rig.PadDisconnect(10, 4);
        rig.Step(20);
        rig.Input.Rumble(0, 1f, 1f, TimeSpan.FromMilliseconds(10));
        rig.Step(20);

        Assert.Equal(0, rig.CommandsOf(PlatformCommandKind.Rumble).Count);
    }

    [Case]
    public static void Rumble_for_a_player_that_does_not_exist_is_an_error()
    {
        using var rig = new Rig();

        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Input.Rumble(1, 1f, 1f, TimeSpan.FromMilliseconds(10)));
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Input.Rumble(-1, 1f, 1f, TimeSpan.FromMilliseconds(10)));
    }

    [Case]
    public static void Pointer_lock_is_asked_for_and_granted_by_the_platform_in_a_later_Frame_and_then_reports_deltas()
    {
        using var rig = new Rig();
        rig.Step(0);
        rig.At(10, InputEventKind.PointerDelta, 8, 8);
        rig.Step(20);
        Assert.Equal(Vector2.Zero, rig.Ticks[0].Look, "no delta is read while the pointer is free");

        rig.Input.SetPointerLock(true);
        Assert.False(rig.Input.PointerLocked, "asking is not having");
        rig.Step(20);
        Assert.Equal(1, rig.CommandsOf(PlatformCommandKind.PointerLock).Single().Id);
        rig.Step(20);
        Assert.True(rig.Input.PointerLocked);

        rig.At(70, InputEventKind.PointerDelta, 6, 4);
        rig.Step(20);
        Assert.Equal(new Vector2(3f, 2f), rig.Ticks[^1].Look, "the Look binding scales the delta by one half");

        rig.Input.SetPointerLock(false);
        rig.Step(20, 2);
        Assert.False(rig.Input.PointerLocked);
        Assert.Equal(0, rig.CommandsOf(PlatformCommandKind.PointerLock).Last().Id);
    }
}
