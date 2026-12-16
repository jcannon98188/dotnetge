using DotNetGE.Graphics;
using DotNetGE.Gui;
using DotNetGE.Gui.Layout;
using DotNetGE.Hosting;
using DotNetGE.Transforms;
using DotNetGE.Tools.DevLauncher;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.DevLauncher;

/// <summary>
/// The Components the engine's own Systems add to a Game's World (Transforms, Sprites, Meshes, GUI nodes) are not the module's, so its generated registry does not describe them; a Reload that captures the World
/// as a Snapshot still has to carry them (ADR 0004), and the launcher says what they are.
/// </summary>
[TestClass]
public sealed class EngineComponentsTests
{
    [TestMethod]
    public void A_Reload_carries_the_engine_Components_of_the_World_through_the_Snapshot()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(DevHostTests.MoversSource);
        using var host = new DevHost(sandbox.ModulePath, hostComponents: EngineComponents.All);
        var world = host.Game.Worlds[0];
        var sprite = world.Create();
        world.Add(sprite, new WorldTransform());
        world.Add(sprite, new Sprite());
        var mesh = world.Create();
        world.Add(mesh, new MeshInstance());
        var root = GuiNodes.CreateRoot(world, 320, 200, new LayoutStyle());
        Sandbox.RunFrames(host.Game, 2);

        sandbox.Build(DevHostTests.MoversSource.Replace("position.X += velocity.Dx;", "position.X += velocity.Dx * 2;", System.StringComparison.Ordinal));
        var result = host.Reload();

        Assert.IsTrue(result.Succeeded, result.Error);
        var reloaded = host.Game.Worlds[0];
        Assert.IsTrue(reloaded.Has<Sprite>(sprite), "the Sprite Entity survived");
        Assert.IsTrue(reloaded.Has<WorldTransform>(sprite));
        Assert.IsTrue(reloaded.Has<MeshInstance>(mesh));
        Assert.IsTrue(reloaded.IsAlive(root), "the GUI root survived");
    }
}
