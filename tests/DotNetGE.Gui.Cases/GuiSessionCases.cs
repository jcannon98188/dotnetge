using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Input;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Gui.Cases;

/// <summary>GUI sessions as Recordings (ADR 0020) and GUI nodes through a Snapshot restore (ADR 0012): the router and the nodes behave the same when replayed or restored.</summary>
public static class GuiSessionCases
{
    private const string SessionLog = "Clicked:1 FocusChanged:1 FocusChanged:2 Clicked:2 ValueChanged:4=7.5 ValueChanged:4=2.5 FocusChanged:3";

    /// <summary>A session that clicks, navigates by Tab and keys, activates, drags a slider, scrolls and clicks into the game, in uneven Frames.</summary>
    private static GuiRig RunSession()
    {
        var rig = new GuiRig();
        rig.Step(0);
        rig.Step(20);
        rig.Click(31, 70, 200, 20);
        rig.Tap(91, 110, Keys.Tab);
        rig.Tap(131, 150, Keys.Tab);
        rig.Tap(171, 190, Keys.Enter);
        rig.Click(211, 230, 800, 500);
        rig.Move(249, 300, 140);
        rig.PointerDown(250, 300, 140);
        rig.Move(270, 100, 140);
        rig.PointerUp(290, 100, 140);
        rig.Wheel(310, 200, 190, -1000);
        rig.Tap(331, 350, Keys.Down);
        foreach (var frame in new[] { 17, 23, 41, 7, 60, 33, 95, 20, 20, 44, 100, 80, 60 })
        {
            rig.Step(frame);
        }

        return rig;
    }

    [Case]
    public static void A_recorded_GUI_session_replays_to_the_same_Events_Focus_and_consumption()
    {
        using var rig = RunSession();
        var recording = rig.Record();

        GuiHost? replayed = null;
        var result = RecordingReplayer.Replay(
            recording,
            options =>
            {
                replayed = new GuiHost(options);
                return replayed.Game;
            },
            GeneratedComponents.All);
        using var _ = replayed!.Game;

        Assert.True(result.Succeeded, result.Mismatch?.Detail);
        Assert.Equal(recording.Frames.Count, result.CheckpointsVerified);
        Assert.Equal(SessionLog, rig.EventLog());
        Assert.Equal(SessionLog, GuiRig.Log(replayed.Events));
        Assert.SequenceEqual(rig.Host.GameSaw, replayed.GameSaw, "what the Game saw");
        Assert.Equal((1, 1), rig.GameSaw(InputControl.PointerButton(1)));
        Assert.True(rig.World.Get<GuiRoot>(rig.Host.Root).Focus == rig.Host.Toggle, "the session ends with the toggle focused; the replay's World matched the Recording's hash after every Frame");
    }

    [Case]
    public static void A_replay_with_the_GUI_consuming_nothing_does_not_reproduce_the_Recording()
    {
        using var rig = RunSession();
        var recording = rig.Record();

        // The same Input Batches on a Game whose GUI never attached: every press reaches the Game, so the World the checkpoints hash differs (or the replay would be vacuous).
        GuiHost? replayed = null;
        var result = RecordingReplayer.Replay(
            recording,
            options =>
            {
                replayed = new GuiHost(options);
                replayed.Game.Input.GuiRouter = null;
                return replayed.Game;
            },
            GeneratedComponents.All);
        using var _ = replayed!.Game;

        Assert.False(result.Succeeded, "without the GUI router the Focus and values never change, and the checkpoints notice");
    }

    [Case]
    public static void A_GUI_Service_attached_before_the_Game_replaced_its_World_routes_input_to_the_new_one_once_told()
    {
        // A host that makes the Game's Services before the World they serve (the dev launcher swaps the World in a Reload) tells the Service where the trees are now.
        using var rig = new GuiRig(prepare: host =>
        {
            host.Game.RestoreWorld(host.Game.World.TakeSnapshot(), GeneratedComponents.All);
            host.Gui.UseWorld(host.Game.World);
        });
        rig.Step(0);
        rig.Step(20);

        rig.Click(31, 70, 200, 20);
        rig.Step(20, 5);

        Assert.Equal("Clicked:1", rig.EventLog());
    }

    [Case]
    public static void GUI_nodes_survive_a_Snapshot_restore_with_their_Focus_values_and_scroll_and_the_layout_runs_again()
    {
        using var first = new GuiRig();
        first.Step(0);
        first.Step(20);
        first.Tap(31, 40, Keys.Tab);
        first.Tap(51, 60, Keys.Tab);
        first.Move(79, 300, 140);
        first.PointerDown(80, 300, 140);
        first.PointerUp(100, 300, 140);
        first.Wheel(110, 200, 190, -1000);
        first.Step(20, 6);
        var snapshot = first.World.TakeSnapshot();
        var before = first.World.Get<GuiRect>(first.Host.Items[0]);

        using var restored = new GuiRig(restore: snapshot);
        restored.Host.Adopt(first.Host);
        var world = restored.World;

        Assert.True(world.Get<GuiRoot>(restored.Host.Root).Focus == restored.Host.Button2, "Focus survives");
        Assert.True((world.Get<GuiState>(restored.Host.Button2).Flags & GuiStateFlags.Focused) != 0, "and the node still shows it");
        Assert.Near(7.5f, world.Get<GuiValue>(restored.Host.Slider).Value, 0.0001f);
        Assert.Near(40f, world.Get<GuiScroll>(restored.Host.Scroll).Y, 0.0001f);
        Assert.Equal(before, world.Get<GuiRect>(restored.Host.Items[0]));

        world.Get<GuiRect>(restored.Host.Items[0]) = default;
        restored.Step(0);
        restored.Step(20, 2);
        Assert.Equal(before, world.Get<GuiRect>(restored.Host.Items[0]));

        restored.Tap(51, 60, Keys.Down);
        restored.Click(81, 100, 200, 100);
        restored.Step(20, 4);
        Assert.Equal("FocusChanged:3 ValueChanged:3=1", restored.EventLog());
    }
}
