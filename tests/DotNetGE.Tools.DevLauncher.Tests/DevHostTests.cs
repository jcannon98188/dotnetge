using System;
using System.Globalization;
using System.IO;
using System.Linq;
using DotNetGE.Tools.DevLauncher;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.DevLauncher;

/// <summary>Whole-module hot reload through <see cref="DevHost"/> (ADR 0004). Each test builds a module from source and rebuilds it in place, as a developer's build does.</summary>
[TestClass]
public sealed class DevHostTests
{
    private const string Header = """
        using System;
        using System.Collections.Generic;
        using System.Globalization;
        using DotNetGE.Ecs;
        using DotNetGE.Systems;

        namespace Game
        {
            public static class Probe
            {
                public static void Log(string line) => ((List<string>)AppContext.GetData("__LOG__")!).Add(line);

                public static string F(float value) => value.ToString(CultureInfo.InvariantCulture);
            }

        """;

    private const string Footer = "}\n";

    private const string Components = """
            [Component] public partial struct Position { public float X; public float Y; }
            [Component] public partial struct Velocity { public float Dx; public float Dy; }

        """;

    /// <summary>Five Entities with a Position and a Velocity; every Frame each moves by its Velocity and writes its new X to the log.</summary>
    private const string Motion = """
            public static class Motion
            {
                [System(Phase.Startup)]
                public static void Spawn(CommandBuffer commands)
                {
                    for (var i = 0; i < 5; i++)
                    {
                        var entity = commands.Create();
                        commands.Add(entity, new Position { X = i, Y = 0 });
                        commands.Add(entity, new Velocity { Dx = 1, Dy = 0.5f });
                    }
                }

                [System(Phase.Update)]
                public static void Move(ref Position position, in Velocity velocity)
                {
                    position.X += velocity.Dx;
                    position.Y += velocity.Dy;
                    Probe.Log("move " + Probe.F(position.X));
                }
            }

        """;

    private static readonly string Movers = Header + Components + Motion + Footer;

    /// <summary>The module the other test classes start from.</summary>
    internal static string MoversSource => Movers;

    private static string Variant(string components, string motion) => Header + components + motion + Footer;

    private static string Edit(string source, string from, string to)
    {
        Assert.IsTrue(source.Contains(from, StringComparison.Ordinal), "the edit applies: " + from);
        return source.Replace(from, to, StringComparison.Ordinal);
    }

    private static float[] Moves(Sandbox sandbox) => sandbox.LogLines("move ").Select(l => float.Parse(l.AsSpan(5), CultureInfo.InvariantCulture)).ToArray();

    [TestMethod]
    public void A_module_built_from_source_loads_and_its_Systems_run_in_the_Game()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(Movers);

        using var host = new DevHost(sandbox.ModulePath);
        Sandbox.RunFrames(host.Game, 3);

        Assert.AreEqual(3, Sandbox.FrameOf(host));
        Assert.AreEqual("TestGame", host.ModuleName);
        Assert.IsTrue(sandbox.LogLines("move ").Any(), "the Update System ran over the spawned Entities");
    }

    [TestMethod]
    public void A_same_module_Reload_at_Frame_N_continues_exactly_like_an_uninterrupted_run()
    {
        using var control = new Sandbox();
        control.Build(Movers);
        using var uninterrupted = new DevHost(control.ModulePath);

        using var subject = new Sandbox();
        subject.Build(Movers);
        using var reloaded = new DevHost(subject.ModulePath);

        for (var frame = 1; frame <= 12; frame++)
        {
            Sandbox.RunFrames(uninterrupted.Game, 1);
            Sandbox.RunFrames(reloaded.Game, 1);
            if (frame == 5)
            {
                var result = reloaded.Reload();
                Assert.IsTrue(result.Succeeded, result.Error);
                Assert.AreEqual(5, result.Frame);
                CollectionAssert.AreEqual(Sandbox.WorldBytes(uninterrupted), Sandbox.WorldBytes(reloaded), "the Reload itself changes nothing");
            }

            CollectionAssert.AreEqual(Sandbox.WorldBytes(uninterrupted), Sandbox.WorldBytes(reloaded), $"the Worlds are equal at Frame {frame}");
        }

        Assert.AreEqual(1, reloaded.ReloadCount);
        CollectionAssert.AreEqual(control.Log, subject.Log, "the Systems saw the same values in the same order");
    }

    [TestMethod]
    public void Editing_a_System_reloads_the_module_and_continues_from_the_Snapshot_at_the_same_Frame()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(Movers);
        using var host = new DevHost(sandbox.ModulePath);
        Sandbox.RunFrames(host.Game, 4);
        var before = Moves(sandbox);
        var beforeBytes = Sandbox.WorldBytes(host);

        sandbox.Build(Edit(Movers, "position.X += velocity.Dx;", "position.X += velocity.Dx * 10;"));
        var result = host.Reload();

        Assert.IsTrue(result.Succeeded, result.Error);
        Assert.AreEqual(4, result.Frame);
        Assert.AreEqual(4, Sandbox.FrameOf(host), "the Game continues at the Frame it was at");
        CollectionAssert.AreEqual(beforeBytes, Sandbox.WorldBytes(host), "the World is the Snapshot, untouched by the Reload");

        Sandbox.RunFrames(host.Game, 1);
        var after = Moves(sandbox);
        Assert.AreEqual(5, Sandbox.FrameOf(host));
        Assert.AreEqual(before.Length + 5, after.Length, "the five Entities moved once more");
        Assert.AreEqual(before[^5] + 10, after[before.Length], 0.0001f, "the edited System ran on the Entities the old build left behind");
    }

    [TestMethod]
    public void A_replaced_build_is_unloaded()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(Movers);
        using var host = new DevHost(sandbox.ModulePath);
        Sandbox.RunFrames(host.Game, 2);

        Assert.IsTrue(host.Reload().Succeeded);
        Sandbox.RunFrames(host.Game, 2);

        Assert.IsNotNull(host.ReplacedBuild);
        for (var attempt = 0; attempt < 20 && host.ReplacedBuild.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.IsFalse(host.ReplacedBuild.IsAlive, "nothing keeps the old build's load context alive");
    }

    [TestMethod]
    public void A_field_added_to_a_Component_starts_zeroed_and_the_others_keep_their_values()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(Movers);
        using var host = new DevHost(sandbox.ModulePath);
        Sandbox.RunFrames(host.Game, 3);
        var before = Moves(sandbox);

        var grown = Edit(Components, "public float X; public float Y; }", "public float X; public float Z; public float Y; }");
        var motion = Edit(Motion, "Probe.Log(\"move \" + Probe.F(position.X));", "position.Z += 100; Probe.Log(\"move \" + Probe.F(position.X)); Probe.Log(\"z \" + Probe.F(position.Z));");
        sandbox.Build(Variant(grown, motion));
        var result = host.Reload();
        Assert.IsTrue(result.Succeeded, result.Error);
        Sandbox.RunFrames(host.Game, 1);

        var after = Moves(sandbox);
        Assert.AreEqual(before[^1] + 1, after[^1], 0.0001f, "X carried over and moved on");
        Assert.IsTrue(sandbox.LogLines("z ").All(z => z == "z 100"), "Z started at zero");
    }

    [TestMethod]
    public void A_field_removed_from_a_Component_is_dropped_and_the_others_keep_their_values()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(Movers);
        using var host = new DevHost(sandbox.ModulePath);
        Sandbox.RunFrames(host.Game, 3);
        var before = Moves(sandbox);

        var shrunk = Edit(Components, "public float Dx; public float Dy; }", "public float Dx; }");
        var motion = Edit(Motion, "position.Y += velocity.Dy;", string.Empty);
        motion = Edit(motion, "new Velocity { Dx = 1, Dy = 0.5f }", "new Velocity { Dx = 1 }");
        sandbox.Build(Variant(shrunk, motion));
        var result = host.Reload();
        Assert.IsTrue(result.Succeeded, result.Error);
        Sandbox.RunFrames(host.Game, 1);

        Assert.AreEqual(before[^1] + 1, Moves(sandbox)[^1], 0.0001f, "Dx carried over");
        Assert.IsTrue(result.Notes.Any(n => n.Contains("Dy", StringComparison.Ordinal)), "the dropped field is reported");
    }

    [TestMethod]
    public void A_field_that_was_only_renamed_is_followed()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(Movers);
        using var host = new DevHost(sandbox.ModulePath);
        Sandbox.RunFrames(host.Game, 3);
        var before = Moves(sandbox);

        var renamed = Edit(Components, "public float Dx;", "public float Speed;");
        var motion = Edit(Motion, "velocity.Dx", "velocity.Speed");
        motion = Edit(motion, "Dx = 1", "Speed = 1");
        sandbox.Build(Variant(renamed, motion));
        var result = host.Reload();
        Assert.IsTrue(result.Succeeded, result.Error);
        Sandbox.RunFrames(host.Game, 1);

        Assert.AreEqual(before[^1] + 1, Moves(sandbox)[^1], 0.0001f, "the old Dx value is the new Speed");
        Assert.IsTrue(result.Notes.Any(n => n.Contains("Speed", StringComparison.Ordinal)), "the inferred rename is reported");
    }

    [TestMethod]
    public void An_authored_converter_rebuilds_a_Component_the_diff_cannot_convert()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(Movers);
        using var host = new DevHost(sandbox.ModulePath);
        Sandbox.RunFrames(host.Game, 3);
        var before = Moves(sandbox);

        var retyped = Edit(Components, "public float Dx;", "public int Dx;");
        var motion = Motion + """
                public static class Converters
                {
                    [ComponentConverter("Game.Velocity")]
                    public static void ConvertVelocity(in ComponentConversion conversion)
                    {
                        conversion.WriteNew<int>("Dx", (int)conversion.ReadOld<float>("Dx") * 7);
                    }
                }

            """;
        sandbox.Build(Variant(retyped, motion));
        var result = host.Reload();
        Assert.IsTrue(result.Succeeded, result.Error);
        Sandbox.RunFrames(host.Game, 1);

        Assert.AreEqual(before[^1] + 7, Moves(sandbox)[^1], 0.0001f, "the converter turned the old 1.0 into 7");
    }

    [TestMethod]
    public void A_Component_the_new_build_no_longer_has_is_dropped_from_every_Entity()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(Movers);
        using var host = new DevHost(sandbox.ModulePath);
        Sandbox.RunFrames(host.Game, 3);
        var before = Moves(sandbox);

        var gone = Edit(Components, "[Component] public partial struct Velocity { public float Dx; public float Dy; }", string.Empty);
        var motion = Edit(Motion, "commands.Add(entity, new Velocity { Dx = 1, Dy = 0.5f });", string.Empty);
        motion = Edit(motion, "public static void Move(ref Position position, in Velocity velocity)", "public static void Move(ref Position position)");
        motion = Edit(motion, "position.X += velocity.Dx;", "position.X += 0;");
        motion = Edit(motion, "position.Y += velocity.Dy;", string.Empty);
        sandbox.Build(Variant(gone, motion));
        var result = host.Reload();
        Assert.IsTrue(result.Succeeded, result.Error);
        Sandbox.RunFrames(host.Game, 1);

        Assert.AreEqual(before[^1], Moves(sandbox)[^1], 0.0001f, "Position survived and the Entities are still there");
        Assert.IsTrue(result.Notes.Any(n => n.Contains("Velocity", StringComparison.Ordinal)), "the dropped Component is reported");
    }

    [TestMethod]
    public void A_build_that_is_not_a_module_leaves_the_old_build_running()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(Movers);
        using var host = new DevHost(sandbox.ModulePath);
        Sandbox.RunFrames(host.Game, 3);
        var bytes = Sandbox.WorldBytes(host);
        var logged = sandbox.Log.Count;

        File.WriteAllBytes(sandbox.ModulePath, [1, 2, 3, 4]);
        var result = host.Reload();

        Assert.IsFalse(result.Succeeded);
        Assert.IsNotNull(result.Error);
        Assert.AreEqual(0, host.ReloadCount);
        CollectionAssert.AreEqual(bytes, Sandbox.WorldBytes(host), "the World is as it was");
        Sandbox.RunFrames(host.Game, 2);
        Assert.IsTrue(sandbox.Log.Count > logged, "the old build keeps running");
    }

    [TestMethod]
    public void Systems_that_cannot_be_ordered_leave_the_old_build_running()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(Movers);
        using var host = new DevHost(sandbox.ModulePath);
        Sandbox.RunFrames(host.Game, 3);
        var bytes = Sandbox.WorldBytes(host);

        sandbox.Build(Edit(Movers, "[System(Phase.Update)]", "[System(Phase.Update)] [After(\"Nowhere.Else\")]"));
        var result = host.Reload();

        Assert.IsFalse(result.Succeeded, "a constraint that names nothing the Game has cannot be scheduled");
        CollectionAssert.AreEqual(bytes, Sandbox.WorldBytes(host));
        Sandbox.RunFrames(host.Game, 1);
        Assert.AreEqual(4, Sandbox.FrameOf(host));
    }
}
