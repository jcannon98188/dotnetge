using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Tools.DevLauncher;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CrateDash.Tests;

/// <summary>
/// Crate Dash under the dev launcher (ADR 0004): the Game's own Components and rules are built into a Game Module, hosted, and rebuilt in place while the Hero runs, as a developer's
/// rebuild does. The Hero keeps running across a Reload, from where it was, and a rule edited in between is the one that runs afterwards.
/// </summary>
[TestClass]
public sealed class HotReloadTests
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(1000.0 / CrateRules.Hz);

    /// <summary>The module's test-only Systems: hold the right key down, and log where the Hero is each Frame (through <see cref="AppContext"/> data, which every load context shares).</summary>
    private const string Probe = """
        using System;
        using System.Collections.Generic;
        using System.Globalization;
        using DotNetGE.Ecs;
        using DotNetGE.Physics2D;
        using DotNetGE.Systems;

        namespace CrateDash;

        public static class Probe
        {
            [System(Phase.FixedUpdate)]
            [Before(CrateRules.ControlSet)]
            public static void HoldRight(ref PlayerInput input) => input.Move = 1;

            [System(Phase.Update)]
            public static void Watch(in Hero hero, in Pose2D pose) =>
                ((List<string>)AppContext.GetData("__LOG__")!).Add(
                    "hero " + pose.Position.X.ToString("R", CultureInfo.InvariantCulture) + " " + hero.Ticks.ToString(CultureInfo.InvariantCulture));
        }
        """;

    private sealed class Workspace : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "dotnetge-crashdash-" + Guid.NewGuid().ToString("N"));
        private readonly string _key = "dotnetge.crashdash." + Guid.NewGuid().ToString("N");

        public Workspace()
        {
            Directory.CreateDirectory(_directory);
            AppContext.SetData(_key, Log);
        }

        public List<string> Log { get; } = [];

        public string ModulePath => Path.Combine(_directory, "CrateDash.dll");

        /// <summary>Builds the Game's sources, with <paramref name="edit"/> applied to the rules file, and the probe over <see cref="ModulePath"/>.</summary>
        public void Build(Func<string, string>? edit = null)
        {
            var rules = GameModuleBuilder.ReadGameSource("CrateRules.cs");
            if (edit is not null)
            {
                var edited = edit(rules);
                Assert.AreNotEqual(rules, edited, "the edit changes the rules");
                rules = edited;
            }

            var sources = new List<string> { rules, Probe.Replace("__LOG__", _key, StringComparison.Ordinal) };
            sources.AddRange(GameModuleBuilder.ModuleFiles.Where(f => f != "CrateRules.cs").Select(GameModuleBuilder.ReadGameSource));
            GameModuleBuilder.Build(ModulePath, sources);
        }

        public DevHost Host()
        {
            var options = CrateDashHost.DefaultOptions();
            options.Components = null;
            return new DevHost(ModulePath, options, DotNetGE.Physics2D.GeneratedComponents.All);
        }

        /// <summary>The Hero's x and tick at each Frame logged so far.</summary>
        public List<(float X, int Ticks)> Hero() =>
            Log.Where(l => l.StartsWith("hero ", StringComparison.Ordinal))
                .Select(l => l.Split(' '))
                .Select(p => (float.Parse(p[1], CultureInfo.InvariantCulture), int.Parse(p[2], CultureInfo.InvariantCulture)))
                .ToList();

        public void Dispose()
        {
            AppContext.SetData(_key, null);
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static void Run(Game game, int frames)
    {
        var surface = new SurfaceDescription(640, 480);
        for (var i = 0; i < frames; i++)
        {
            var frame = game.Services.Get<TimeService>().FrameCount + 1;
            game.Frame(new FrameRequest(Step * frame, surface), InputBatch.Empty);
        }
    }

    [TestMethod]
    public void The_Game_builds_into_a_module_and_the_Hero_runs_at_the_speed_of_the_rules()
    {
        using var workspace = new Workspace();
        workspace.Build();

        using var host = workspace.Host();
        Run(host.Game, 40);

        Assert.AreEqual("CrateDash", host.ModuleName);
        var hero = workspace.Hero();
        Assert.IsTrue(hero.Count >= 39, "the Hero was watched each Frame");
        var perFrame = hero[^1].X - hero[^2].X;
        Assert.AreEqual(CrateRules.RunSpeed / CrateRules.Hz, perFrame, 0.02f, "the Hero runs RunSpeed metres a second: " + perFrame + " m a Frame");
    }

    [TestMethod]
    public void Editing_the_run_speed_and_reloading_mid_run_keeps_the_Hero_going_at_the_new_speed()
    {
        using var workspace = new Workspace();
        workspace.Build();
        using var host = workspace.Host();
        Run(host.Game, 40);
        var before = workspace.Hero();
        var xBefore = before[^1].X;
        var ticksBefore = before[^1].Ticks;

        workspace.Build(rules => rules.Replace("public const float RunSpeed = 6f;", "public const float RunSpeed = 9f;", StringComparison.Ordinal));
        var result = host.Reload();
        Assert.IsTrue(result.Succeeded, result.Error);
        Assert.AreEqual(1, host.ReloadCount);
        Run(host.Game, 10);

        var after = workspace.Hero();
        Assert.IsTrue(after.Count >= before.Count + 10, "the Hero kept being watched through the Reload");
        var first = after[before.Count];
        Assert.IsTrue(Math.Abs(first.X - xBefore) < 0.3f, "the Hero carried on from where it was: " + xBefore + " to " + first.X);
        Assert.AreEqual(ticksBefore + 1, first.Ticks, "the round's clock carried on");
        var perFrame = after[^1].X - after[^2].X;
        Assert.AreEqual(9f / CrateRules.Hz, perFrame, 0.02f, "the Hero runs at the edited speed: " + perFrame + " m a Frame");
    }

    [TestMethod]
    public void A_Reload_of_an_unchanged_module_keeps_the_round_and_the_crates()
    {
        using var workspace = new Workspace();
        workspace.Build();
        using var host = workspace.Host();
        Run(host.Game, 100);
        var entities = host.Game.World.EntityCount;
        var before = workspace.Hero();

        var result = host.Reload();
        Run(host.Game, 1);

        Assert.IsTrue(result.Succeeded, result.Error);
        Assert.IsTrue(host.Game.World.EntityCount >= entities - 1, "the World was carried over: " + entities + " Entities before, " + host.Game.World.EntityCount + " after");
        var after = workspace.Hero();
        Assert.AreEqual(before[^1].Ticks + 1, after[^1].Ticks, "the round went on");
        Assert.IsTrue(Math.Abs(after[^1].X - before[^1].X) < 0.3f, "the Hero did not jump");
    }

    [TestMethod]
    public void A_build_still_being_written_leaves_the_running_Game_alone()
    {
        using var workspace = new Workspace();
        workspace.Build();
        using var host = workspace.Host();
        Run(host.Game, 20);
        var before = workspace.Hero()[^1];

        File.WriteAllBytes(workspace.ModulePath, [1, 2, 3, 4]);
        var result = host.Reload();
        Run(host.Game, 5);

        Assert.IsFalse(result.Succeeded, "a file that is not a module is not loaded");
        Assert.AreEqual(0, host.ReloadCount);
        Assert.AreEqual(25, host.Game.Services.Get<TimeService>().FrameCount);
        var after = workspace.Hero()[^1];
        Assert.AreEqual(before.Ticks + 5, after.Ticks, "the old build kept running");
    }
}
