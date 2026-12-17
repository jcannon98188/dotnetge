using System.Numerics;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Input.Cases;

/// <summary>The Action State is a Resource of its World: it is in Snapshots and in the World hash that a Recording's checkpoints carry (ADR 0034).</summary>
public static class ActionStateResourceCases
{
    private static Rig Session(bool injectCancel)
    {
        var rig = new Rig();
        var injected = !injectCancel;
        rig.Host.InputPhaseWork = host =>
        {
            if (!injected && host.InputPhases >= 4)
            {
                injected = true;
                host.Actions!.Inject(Menu.Cancel, true);
            }
        };
        rig.Step(0);
        rig.KeyDown(15, Keys.W);
        rig.Step(20, 8);
        return rig;
    }

    [Case]
    public static void An_Action_nothing_copies_into_a_Component_still_changes_the_World_hash_checkpoint()
    {
        // Menu.Cancel is read by the probe Systems but never accumulated into the Avatar, so before the Action State was in the World nothing but the Action State differed.
        using var plain = Session(injectCancel: false);
        using var cancelled = Session(injectCancel: true);

        Assert.Equal(plain.Host.Avatar, cancelled.Host.Avatar, "the Avatar, the only Component, is the same in both Games");
        var before = plain.Record().Frames;
        var after = cancelled.Record().Frames;
        Assert.Equal(before.Count, after.Count);
        Assert.Equal(before[0].WorldHash, after[0].WorldHash, "the first Frame is before the injection");
        Assert.NotEqual(before[^1].WorldHash, after[^1].WorldHash, "the last Frame is after it");
    }

    [Case]
    public static void A_Snapshot_of_a_World_restores_its_Action_State_whichever_is_done_first()
    {
        using var source = new Rig();
        source.Step(0);
        source.KeyDown(15, Keys.W);
        source.Step(20, 6);
        source.Actions!.Inject(Gameplay.Throttle, 0.25f);
        var expectedMove = source.Actions!.Get(Gameplay.Move);
        Assert.NotEqual(Vector2.Zero, expectedMove, "W is held, so the session is not trivially neutral");
        var snapshot = source.Game.World.TakeSnapshot();

        foreach (var registerFirst in new[] { true, false })
        {
            var restored = new TestGame(new GameOptions { FixedUpdatesPerSecond = TestGame.Hz }, register: registerFirst);
            using var game = restored.Game;
            game.RestoreWorld(snapshot, GeneratedComponents.All);
            var actions = registerFirst ? restored.Actions! : restored.Register();

            var label = registerFirst ? "registered before the restore" : "registered after the restore";
            Assert.Equal(expectedMove, actions.Get(Gameplay.Move), label);
            Assert.Equal(0.25f, actions.Get(Gameplay.Throttle), label);
            Assert.SequenceEqual(snapshot.Bytes.ToArray(), game.World.TakeSnapshot().Bytes.ToArray(), label + ": the restored World snapshots to the bytes it was restored from");
        }
    }
}
