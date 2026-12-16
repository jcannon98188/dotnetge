using System;
using System.Linq;
using System.Text;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Input.Cases;

/// <summary>Rebinding and Binding Overrides: how a player's own Bindings replace the defaults, and how they are kept in User Data Storage (ADR 0031).</summary>
public static class RebindCases
{
    private const string OverridesName = "input-bindings";

    private static string Stored(Rig rig) => Encoding.UTF8.GetString(rig.Layer.ReadStored(StorageArea.UserData, OverridesName) ?? []);

    private static RebindResult Capture(Rig rig, string action, string binding, Action press, string? part = null)
    {
        rig.Input.BeginRebind(0, action, binding, part);
        rig.Step(20);
        Assert.True(rig.Input.IsRebinding(0), "the rebind began with the next Frame");
        press();
        rig.Step(20, 2);
        Assert.False(rig.Input.IsRebinding(0), "the capture is over");
        return rig.Host.RebindResults.Single();
    }

    [Case]
    public static void A_rebind_captures_the_next_press_and_the_Game_never_sees_it()
    {
        using var rig = new Rig();
        rig.Step(0);

        var result = Capture(rig, "Gameplay.Jump", "kb", () => rig.Tap(30, 50, Keys.Z));

        Assert.True(result.Captured);
        Assert.Equal(0, result.Player);
        Assert.Equal("Gameplay.Jump", result.Action);
        Assert.Equal("kb", result.BindingId);
        Assert.Equal(InputControl.Key(Keys.Z), result.Control);
        Assert.Equal(0, result.Modifiers.Count);
        Assert.Equal(0, result.Conflicts.Count);
        Assert.False(rig.Ticks.Any(s => s.Jump.Pressed || s.Jump.Held), "the press that named the control was not an Action");
    }

    [Case]
    public static void An_applied_rebind_replaces_the_Binding_and_is_saved_as_a_Binding_Override()
    {
        using var rig = new Rig();
        rig.Step(0);
        var result = Capture(rig, "Gameplay.Jump", "kb", () => rig.Tap(30, 50, Keys.Z));

        Assert.True(rig.Actions!.ApplyRebind(result));
        rig.KeyDown(110, Keys.Space);
        rig.KeyUp(130, Keys.Space);
        rig.Tap(150, 170, Keys.Z);
        rig.Step(20, 7);

        // Space (down at 110 ms, up at 130) is no longer a Binding of Jump; Z (150 to 170) is.
        Assert.Equal("....PR.", Rig.Pattern(rig.Ticks.Skip(3), s => s.Jump));

        var document = Stored(rig);
        Assert.True(document.Contains("Gameplay.Jump", StringComparison.Ordinal) && document.Contains("key:Z", StringComparison.Ordinal), document);
        var parsed = BindingOverrides.Parse(document);
        Assert.NotNull(parsed.Find("Gameplay.Jump", "kb"));
        Assert.Null(parsed.Find("Gameplay.Jump", "pad"), "only what was changed is kept");
        Assert.Equal(parsed.ToText(), rig.Input.Overrides.ToText());
    }

    [Case]
    public static void Modifiers_held_while_capturing_make_a_chord()
    {
        using var rig = new Rig();
        rig.Step(0);

        var result = Capture(rig, "Gameplay.Jump", "kb", () =>
        {
            rig.KeyDown(30, Keys.LeftShift);
            rig.KeyDown(32, Keys.Z);
            rig.KeyUp(50, Keys.Z);
            rig.KeyUp(52, Keys.LeftShift);
        });

        Assert.True(result.Captured);
        Assert.Equal(InputControl.Key(Keys.Z), result.Control);
        Assert.SequenceEqual(new[] { InputControl.Key(Keys.LeftShift) }, result.Modifiers);
        Assert.True(rig.Actions!.ApplyRebind(result));

        rig.Tap(110, 130, Keys.Z);
        rig.KeyDown(150, Keys.LeftShift);
        rig.Tap(170, 190, Keys.Z);
        rig.KeyUp(210, Keys.LeftShift);
        rig.Step(20, 8);

        // Z alone (110 to 130 ms) does nothing; with Shift (down at 150, Z 170 to 190) it jumps.
        Assert.Equal(".....PR.", Rig.Pattern(rig.Ticks.Skip(3), s => s.Jump));
    }

    [Case]
    public static void A_rebind_reports_the_Bindings_that_already_use_the_control()
    {
        using var rig = new Rig();
        rig.Step(0);

        var result = Capture(rig, "Gameplay.Fire", "mouse", () => rig.Tap(30, 50, Keys.Space));

        Assert.True(result.Captured);
        var conflict = result.Conflicts.Single();
        Assert.Equal("Gameplay.Jump", conflict.Action);
        Assert.Equal("kb", conflict.BindingId);
    }

    [Case]
    public static void The_cancel_control_ends_a_rebind_and_changes_nothing()
    {
        using var rig = new Rig();
        rig.Step(0);

        var result = Capture(rig, "Gameplay.Jump", "kb", () => rig.Tap(30, 50, Keys.Escape));
        rig.Tap(110, 130, Keys.Space);
        rig.Step(20, 4);

        Assert.False(result.Captured);
        Assert.False(rig.Actions!.ApplyRebind(result), "a cancel has nothing to apply");
        Assert.True(rig.Ticks.Any(s => s.Jump.Pressed), "Space still jumps");
        Assert.Equal(string.Empty, Stored(rig));
    }

    [Case]
    public static void A_gamepad_press_can_be_captured_and_a_pushed_stick_too()
    {
        using var rig = new Rig();
        rig.Step(0);
        rig.PadConnect(5, 1, 7);
        rig.Step(20);

        var button = Capture(rig, "Gameplay.Jump", "pad", () => rig.PadButton(70, 1, 3, true));
        Assert.Equal(InputControl.GamepadButton(3), button.Control);
        Assert.Equal(0, button.Modifiers.Count);

        rig.PadButton(130, 1, 3, false);
        rig.Input.BeginRebind(0, "Gameplay.Move", "stick", "x");
        rig.Step(20, 2);
        rig.PadAxis(210, 1, 2, 30000);
        rig.Step(20, 5);
        var axis = rig.Host.RebindResults.Last();
        Assert.True(axis.Captured);
        Assert.Equal("x", axis.Part);
        Assert.Equal(InputControl.GamepadAxis(2), axis.Control);
    }

    [Case]
    public static void Binding_Overrides_come_from_Storage_a_Frame_after_the_Game_registers_and_the_defaults_hold_until_then()
    {
        var overrides = new BindingOverrides();
        overrides.Set("Gameplay.Jump", Binding.Single("kb", InputControl.Key(Keys.Z)));
        using var rig = new Rig();
        rig.Seed(OverridesName, overrides.ToText());

        rig.Step(0);
        Assert.False(rig.Input.OverridesLoaded, "the read has been asked for, not answered");
        Assert.Equal(InputControl.Key(Keys.Space), rig.Actions!.BindingsOf("Gameplay.Jump").Single(b => b.Id == "kb").Controls[0]);

        rig.KeyDown(10, Keys.Space);
        rig.KeyUp(30, Keys.Space);
        rig.Tap(50, 70, Keys.Z);
        rig.Step(20, 4);

        Assert.True(rig.Input.OverridesLoaded);
        Assert.Null(rig.Input.OverridesError);
        Assert.Equal(InputControl.Key(Keys.Z), rig.Actions.BindingsOf("Gameplay.Jump").Single(b => b.Id == "kb").Controls[0]);
        Assert.Equal(InputControl.GamepadButton(0), rig.Actions.BindingsOf("Gameplay.Jump").Single(b => b.Id == "pad").Controls[0], "the Bindings the file does not mention stay as they were");
        Assert.Equal("..PR", Rig.Pattern(rig.Ticks, s => s.Jump), "Space (10 to 30 ms), which the file replaced, does nothing; Z (50 to 70 ms) jumps");
    }

    [Case]
    public static void A_Binding_Overrides_file_that_cannot_be_read_leaves_the_defaults_and_says_why()
    {
        using var rig = new Rig();
        rig.Seed(OverridesName, "{ this is not a bindings file");

        rig.Step(0);
        rig.Tap(10, 30, Keys.Space);
        rig.Step(20, 3);

        Assert.NotNull(rig.Input.OverridesError);
        Assert.True(rig.Ticks.Any(s => s.Jump.Pressed), "the defaults are in force");
    }

    [Case]
    public static void Resetting_a_Binding_brings_back_its_default_and_drops_the_Override()
    {
        using var rig = new Rig();
        rig.Step(0);
        rig.Actions!.SetBinding("Gameplay.Jump", Binding.Single("kb", InputControl.Key(Keys.Z)));
        rig.Tap(10, 30, Keys.Space);
        rig.Tap(50, 70, Keys.Z);
        rig.Step(20, 4);
        Assert.Equal("..PR", Rig.Pattern(rig.Ticks, s => s.Jump), "Z, not Space");

        Assert.True(rig.Actions.ResetBinding("Gameplay.Jump", "kb"));
        Assert.False(rig.Actions.ResetBinding("Gameplay.Jump", "kb"), "nothing left to reset");
        rig.Tap(90, 110, Keys.Space);
        rig.Step(20, 4);

        Assert.Equal("PR..", Rig.Pattern(rig.Ticks.Skip(4), s => s.Jump), "Space jumps again");
        Assert.Null(BindingOverrides.Parse(Stored(rig)).Find("Gameplay.Jump", "kb"));
    }

    [Case]
    public static void Resetting_every_Binding_empties_the_Overrides()
    {
        using var rig = new Rig();
        rig.Step(0);
        rig.Actions!.SetBinding("Gameplay.Jump", Binding.Single("kb", InputControl.Key(Keys.Z)));
        rig.Actions.SetBinding("Menu.Confirm", Binding.Single("kb", InputControl.Key(Keys.Tab)));
        rig.Step(20, 3);
        Assert.NotNull(BindingOverrides.Parse(Stored(rig)).Find("Gameplay.Jump", "kb"));
        Assert.NotNull(BindingOverrides.Parse(Stored(rig)).Find("Menu.Confirm", "kb"));

        rig.Actions.ResetAllBindings();
        rig.Step(20, 3);

        Assert.Null(BindingOverrides.Parse(Stored(rig)).Find("Gameplay.Jump", "kb"));
        Assert.Null(BindingOverrides.Parse(Stored(rig)).Find("Menu.Confirm", "kb"));
    }

    [Case]
    public static void A_rebind_of_something_that_is_not_there_is_refused_at_once()
    {
        using var rig = new Rig();

        Assert.Throws<ArgumentException>(() => rig.Input.BeginRebind(0, "Gameplay.Nope", "kb"));
        Assert.Throws<ArgumentException>(() => rig.Input.BeginRebind(0, "Gameplay.Jump", "nope"));
        Assert.Throws<ArgumentException>(() => rig.Input.BeginRebind(0, "Gameplay.Move", "wasd", "diagonal"));
        Assert.Throws<ArgumentException>(() => rig.Input.BeginRebind(0, "Gameplay.Move", "wasd"));
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Input.BeginRebind(3, "Gameplay.Jump", "kb"));
    }
}
