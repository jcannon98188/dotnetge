using System;
using System.Collections.Generic;
using DotNetGE.Hosting;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Platform.Headless.Cases;

/// <summary>The Platform Layer contract (ADR 0016): a Frame Request and an Input Batch in, recorded Platform Commands out, on the layer's own clock.</summary>
public static class PlatformCases
{
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(20);

    [Case]
    public static void Scripted_input_is_delivered_in_the_Frame_whose_time_covers_it_and_only_once()
    {
        var game = ObserveInput(out var seen);
        using var _ = game;
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);
        layer.ScriptInput(TimeSpan.FromMilliseconds(30), new InputEvent(InputEventKind.KeyDown, TimeSpan.FromMilliseconds(30), a: 4));
        layer.ScriptInput(TimeSpan.FromMilliseconds(70), new InputEvent(InputEventKind.KeyUp, TimeSpan.FromMilliseconds(70), a: 4));

        layer.Step(Frame); // 20 ms: nothing yet.
        layer.Step(Frame); // 40 ms: the key down.
        layer.Step(Frame); // 60 ms: nothing new.
        layer.Step(Frame); // 80 ms: the key up.
        layer.Step(Frame); // 100 ms: nothing new.

        Assert.SequenceEqual(["", "KeyDown", "", "KeyUp", ""], seen);
    }

    [Case]
    public static void Input_scripted_for_the_same_Frame_arrives_in_time_order_whatever_order_it_was_scripted()
    {
        var game = ObserveInput(out var seen);
        using var _ = game;
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);
        layer.ScriptInput(TimeSpan.FromMilliseconds(15), new InputEvent(InputEventKind.FocusLost, TimeSpan.FromMilliseconds(15)));
        layer.ScriptInput(TimeSpan.FromMilliseconds(5), new InputEvent(InputEventKind.FocusGained, TimeSpan.FromMilliseconds(5)));
        layer.ScriptInput(TimeSpan.FromMilliseconds(15), new InputEvent(InputEventKind.QuitRequested, TimeSpan.FromMilliseconds(15)));

        layer.Step(Frame);

        Assert.SequenceEqual(["FocusGained FocusLost QuitRequested"], seen);
    }

    [Case]
    public static void Scripted_text_reaches_the_Game_through_the_batch_text_arena()
    {
        var texts = new List<string>();
        PlatformService? platform = null;
        var systems = new[]
        {
            new SystemDescriptor("Text.Input", Phase.Input, (_, _) =>
            {
                var batch = platform!.Input;
                foreach (var e in batch.Events.Span)
                {
                    if (e.Kind == InputEventKind.Text)
                    {
                        texts.Add(batch.TextOf(e).ToString());
                    }
                }
            }),
        };
        using var game = new Game(systems);
        platform = game.Services.Get<PlatformService>();
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);
        layer.ScriptText(TimeSpan.FromMilliseconds(5), "he");
        layer.ScriptText(TimeSpan.FromMilliseconds(6), "llo wörld");

        layer.Step(Frame);

        Assert.SequenceEqual(["he", "llo wörld"], texts);
    }

    [Case]
    public static void Input_cannot_be_scripted_into_the_past()
    {
        using var game = new Game([]);
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);
        layer.Step(Frame);

        Assert.Throws<ArgumentOutOfRangeException>(() => layer.ScriptInput(TimeSpan.FromMilliseconds(5), new InputEvent(InputEventKind.FocusLost, TimeSpan.FromMilliseconds(5))));
        layer.ScriptInput(Frame, new InputEvent(InputEventKind.FocusLost, Frame));
    }

    [Case]
    public static void Systems_see_the_current_Frame_Request_through_the_platform_Service()
    {
        var stamps = new List<TimeSpan>();
        PlatformService? platform = null;
        var systems = new[] { new SystemDescriptor("Req.Update", Phase.Update, (_, _) => stamps.Add(platform!.Request.Timestamp)) };
        using var game = new Game(systems);
        platform = game.Services.Get<PlatformService>();
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);

        layer.Step(Frame);
        layer.Step(Frame);

        Assert.SequenceEqual([Frame, Frame + Frame], stamps);
    }

    [Case]
    public static void Platform_Commands_issued_by_Systems_are_recorded_by_the_layer_in_order()
    {
        PlatformService? platform = null;
        var systems = new[]
        {
            new SystemDescriptor("Cmd.Update", Phase.Update, (_, _) =>
            {
                platform!.SetWindowTitle("Level 1");
                platform.Quit();
            }),
        };
        using var game = new Game(systems);
        platform = game.Services.Get<PlatformService>();
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);

        Assert.False(layer.QuitRequested, "before any Frame");
        layer.Step(Frame);

        Assert.Equal(2, layer.Commands.Count);
        Assert.Equal(PlatformCommandKind.SetWindowTitle, layer.Commands[0].Kind);
        Assert.Equal("Level 1", layer.Commands[0].Text);
        Assert.Equal(PlatformCommandKind.Quit, layer.Commands[1].Kind);
        Assert.True(layer.QuitRequested, "after the Quit command");
    }

    [Case]
    public static void Each_command_is_delivered_to_the_layer_once()
    {
        PlatformService? platform = null;
        var issued = false;
        var systems = new[]
        {
            new SystemDescriptor("Cmd.Once", Phase.Update, (_, _) =>
            {
                if (!issued)
                {
                    issued = true;
                    platform!.SetWindowTitle("Only once");
                }
            }),
        };
        using var game = new Game(systems);
        platform = game.Services.Get<PlatformService>();
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);

        layer.Step(Frame);
        layer.Step(Frame);
        layer.Step(Frame);

        Assert.Equal(1, layer.Commands.Count);
    }

    [Case]
    public static void A_Surface_change_bumps_the_generation_and_reaches_the_next_Frame_Request()
    {
        var surfaces = new List<SurfaceDescription>();
        PlatformService? platform = null;
        var systems = new[] { new SystemDescriptor("Surf.Update", Phase.Update, (_, _) => surfaces.Add(platform!.Request.Surface)) };
        using var game = new Game(systems);
        platform = game.Services.Get<PlatformService>();
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);

        layer.Step(Frame);
        layer.Resize(800, 600, 2f);
        layer.Step(Frame);
        layer.Step(Frame);

        Assert.Equal(3, surfaces.Count);
        Assert.Equal(1280, surfaces[0].Width);
        Assert.Equal(800, surfaces[1].Width);
        Assert.Equal(600, surfaces[1].Height);
        Assert.Near(2.0, surfaces[1].DisplayScale, 1e-9);
        Assert.True(surfaces[1].Generation > surfaces[0].Generation, "a resize is a new generation");
        Assert.Equal(surfaces[1].Generation, surfaces[2].Generation, "no change, same generation");
    }

    [Case]
    public static void A_layer_reports_the_Platform_Layer_interface_version_and_what_it_is()
    {
        IPlatformLayer layer = new HeadlessPlatformLayer();

        Assert.Equal(PlatformInterface.Version, layer.InterfaceVersion);
        Assert.Equal(PlatformKind.Headless, layer.Info.Kind);
    }

    [Case]
    public static void A_layer_refuses_a_second_Game_and_a_Step_with_no_Game_or_a_negative_delta()
    {
        var layer = new HeadlessPlatformLayer();
        Assert.Throws<InvalidOperationException>(() => layer.Step(Frame));

        using var game = new Game([]);
        layer.Run(game);

        using var another = new Game([]);
        Assert.Throws<InvalidOperationException>(() => layer.Run(another));
        Assert.Throws<ArgumentOutOfRangeException>(() => layer.Step(TimeSpan.FromMilliseconds(-1)));
    }

    private static Game ObserveInput(out List<string> seen)
    {
        var list = new List<string>();
        seen = list;
        PlatformService? platform = null;
        var systems = new[]
        {
            new SystemDescriptor("Obs.Input", Phase.Input, (_, _) =>
            {
                var kinds = new List<string>();
                foreach (var e in platform!.Input.Events.Span)
                {
                    kinds.Add(e.Kind.ToString());
                }

                list.Add(string.Join(' ', kinds));
            }),
        };
        var game = new Game(systems);
        platform = game.Services.Get<PlatformService>();
        return game;
    }
}
