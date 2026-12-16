using System.Collections.Generic;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;
using DotNetGE.Tools.DevLauncher;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.DevLauncher;

/// <summary>
/// The Systems the host adds beside the module's (the engine's Renderers and Transform Systems, ADR 0004, ADR 0008). They are made once the Game exists, because they need its Services,
/// and a Reload builds the new module's Schedule with them again.
/// </summary>
[TestClass]
public sealed class HostSystemsTests
{
    private static SystemDescriptor Counter(List<string> log, string name) => new(name, Phase.Update, (_, _) => log.Add(name));

    [TestMethod]
    public void A_host_System_runs_beside_the_module_Systems_and_is_made_with_the_Game()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(DevHostTests.MoversSource);
        var hostLog = new List<string>();
        Game? made = null;

        using var host = new DevHost(
            sandbox.ModulePath,
            hostSystems: game =>
            {
                made = game;
                return [Counter(hostLog, "host")];
            });
        Sandbox.RunFrames(host.Game, 3);

        Assert.AreSame(host.Game, made, "the host asked for its Systems with the Game they will run in");
        CollectionAssert.AreEqual(new[] { "host", "host", "host" }, hostLog, "the host System ran once a Frame");
        Assert.IsTrue(sandbox.LogLines("move ").Any(), "the module's System ran too");
    }

    [TestMethod]
    public void The_host_is_told_of_every_World_the_Game_runs_before_the_Frame_that_uses_it()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(DevHostTests.MoversSource);
        var told = new List<World>();
        using var host = new DevHost(
            sandbox.ModulePath,
            hostSystems: _ => [Counter([], "host")],
            worldReplaced: world => told.Add(world));
        Assert.AreEqual(1, told.Count, "the World the host's Systems run in, before any Frame");
        Assert.AreSame(host.Game.Worlds[0], told[0]);
        Sandbox.RunFrames(host.Game, 1);

        sandbox.Build(DevHostTests.MoversSource.Replace("position.X += velocity.Dx;", "position.X += velocity.Dx * 2;", System.StringComparison.Ordinal));
        var result = host.Reload();

        Assert.IsTrue(result.Succeeded, result.Error);
        Assert.AreEqual(2, told.Count, "and the World a Reload made");
        Assert.AreSame(host.Game.Worlds[0], told[1]);
        Assert.AreNotSame(told[0], told[1]);
    }

    [TestMethod]
    public void A_Reload_keeps_the_host_Systems_and_the_Frame_count()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(DevHostTests.MoversSource);
        var hostLog = new List<string>();
        var made = 0;
        using var host = new DevHost(
            sandbox.ModulePath,
            hostSystems: _ =>
            {
                made++;
                return [Counter(hostLog, "host")];
            });
        Sandbox.RunFrames(host.Game, 2);

        sandbox.Build(DevHostTests.MoversSource.Replace("position.X += velocity.Dx;", "position.X += velocity.Dx * 2;", System.StringComparison.Ordinal));
        var result = host.Reload();
        Sandbox.RunFrames(host.Game, 2);

        Assert.IsTrue(result.Succeeded, result.Error);
        Assert.AreEqual(1, made, "the host Systems are made once, not for every build of the module");
        Assert.AreEqual(4, hostLog.Count, "the host System ran in every Frame, before and after the Reload");
        Assert.AreEqual(4, Sandbox.FrameOf(host));
    }
}
