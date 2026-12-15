using System;
using System.Linq;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Hosting;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>How the Game drives the Asset Service: one pump at the start of every Frame (ADR 0016, ADR 0017).</summary>
public static class GameAssetCases
{
    private static FrameRequest FrameAt(int milliseconds) => new(TimeSpan.FromMilliseconds(milliseconds), new SurfaceDescription(640, 360));

    [Case]
    public static void A_Game_with_a_Content_Area_pumps_its_Asset_Service_at_the_start_of_every_Frame()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var options = new GameOptions { ContentArea = Harness.AreaOf(baked), ExpectedContentBuildId = baked.BuildId };
        using var game = new Game(Array.Empty<SystemDescriptor>(), options);
        var assets = game.Services.Get<AssetService>();
        var loaders = new Loaders();
        loaders.RegisterAll(assets);
        var hero = Harness.Ref("textures/hero.png");

        assets.Load(Harness.Set("boot.set"));
        Assert.Equal(AssetState.NotLoaded, assets.GetStatus(hero).State);
        Assert.Equal(0, assets.Events.Count);

        game.Frame(FrameAt(0), InputBatch.Empty);
        // The Set's members are not known until the manifest and pack indexes are read, so the request shows as a Loading Set before any member is.
        Assert.Equal(AssetState.Loading, assets.GetSetStatus(Harness.Set("boot.set")).State);
        Assert.Equal(AssetState.NotLoaded, assets.GetStatus(hero).State);

        var frames = 1;
        while (assets.GetStatus(hero).State != AssetState.Ready && frames < 50)
        {
            game.Frame(FrameAt(16 * frames), InputBatch.Empty);
            frames++;
        }

        Assert.Equal(AssetState.Ready, assets.GetStatus(hero).State);
        Assert.True(frames <= 4, "a Content Area that answers at once loads a one Asset Set in a few Frames, took " + frames);
        Assert.True(ReferenceEquals(assets, game.Assets), "the Game exposes the service it registered");
    }

    [Case]
    public static void A_Memory_Warning_the_Game_forwards_unloads_nothing()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        using var game = new Game(Array.Empty<SystemDescriptor>(), new GameOptions { ContentArea = Harness.AreaOf(baked) });
        var assets = game.Assets!;
        new Loaders().RegisterAll(assets);
        assets.Load(Harness.Set("boot.set"));
        for (var frame = 0; frame < 6; frame++)
        {
            game.Frame(FrameAt(16 * frame), InputBatch.Empty);
        }

        assets.NotifyMemoryWarning();
        game.Frame(FrameAt(200), InputBatch.Empty);

        Assert.Equal(AssetState.Ready, assets.GetStatus(Harness.Ref("textures/hero.png")).State);
        Assert.Equal(0, assets.Events.Count);
    }

    [Case]
    public static void A_Game_without_a_Content_Area_has_no_Asset_Service()
    {
        using var game = new Game(Array.Empty<SystemDescriptor>());

        Assert.False(game.Services.TryGet<AssetService>(out _), "no Content Area, no service");
        Assert.Null(game.Assets);
    }
}
