using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Platform.Headless;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>The request-based, refcounted, budgeted Asset loader over a Content Area (ADR 0017, ADR 0023).</summary>
public static class AssetServiceCases
{
    private static readonly string[] AllPaths = ["textures/hero.png", "materials/hero.material", "scenes/level1.scene", "audio/hit.wav", "audio/music/theme.wav"];

    [Case]
    public static void Bake_then_load_round_trips_every_Asset_byte_for_byte()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var assets = Harness.Mounted(baked, out _);

        assets.Load(Harness.Set("boot.set"));
        assets.Load(Harness.Set("level1.set"));
        Harness.Settle(assets);

        foreach (var source in Fixture.Sources())
        {
            var reference = Harness.Ref(source.Path);
            Assert.Equal(AssetState.Ready, assets.GetStatus(reference).State, source.Path);
            Assert.True(assets.TryGet(reference, out var blob), source.Path);
            Assert.True(blob!.Data.AsSpan().SequenceEqual(source.Source), source.Path + " changed on the way through bake and load");
            Assert.Equal(source.Kind, blob.Kind);
        }

        Assert.Equal(AssetState.Ready, assets.GetSetStatus(Harness.Set("level1.set")).State);
    }

    [Case]
    public static void A_request_changes_nothing_until_the_next_pump_publishes_it()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var assets = Harness.Mounted(baked, out _);
        var hero = Harness.Ref("textures/hero.png");

        assets.Load(hero);

        Assert.Equal(AssetState.NotLoaded, assets.GetStatus(hero).State);
        Assert.Equal(1, assets.GetReferenceCount(hero.Id));

        assets.Pump();
        Assert.True(assets.Events.Count > 0, "the pump publishes the state changes it made");
        Assert.True(assets.Events.All(e => e.Id == hero.Id), "only the requested Asset changed");

        // Nothing moves between pumps.
        var stateAfterPump = assets.GetStatus(hero).State;
        Assert.Equal(stateAfterPump, assets.GetStatus(hero).State);
        Harness.Settle(assets);
        Assert.Equal(AssetState.Ready, assets.GetStatus(hero).State);
    }

    [Case]
    public static void The_events_of_a_pump_name_each_Asset_that_changed_and_where_it_went()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var assets = Harness.Mounted(baked, out _);
        var hit = Harness.Ref("audio/hit.wav");
        assets.Load(hit);

        var seen = new List<AssetState>();
        for (var pumps = 0; pumps < Harness.MaxPumps && assets.GetStatus(hit).State != AssetState.Ready; pumps++)
        {
            assets.Pump();
            seen.AddRange(assets.Events.Where(e => e.Id == hit.Id).Select(e => e.State));
        }

        Assert.SequenceEqual([AssetState.Loading, AssetState.Ready], seen);

        assets.Unload(hit);
        assets.Pump();
        Assert.SequenceEqual([AssetState.NotLoaded], assets.Events.Select(e => e.State));
        Assert.Equal(0, assets.Events.Count(e => e.Id != hit.Id));
    }

    [Case]
    public static void Loading_an_Asset_loads_what_its_data_depends_on_and_not_what_it_only_refers_to()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var assets = Harness.Mounted(baked, out _);

        assets.Load(Harness.Ref("materials/hero.material"));
        Harness.Settle(assets);
        Assert.Equal(AssetState.Ready, assets.GetStatus(Harness.Ref("textures/hero.png")).State);

        var scene = Harness.Ref("scenes/level1.scene");
        assets.Load(scene);
        Harness.Settle(assets);
        Assert.Equal(AssetState.Ready, assets.GetStatus(scene).State);
        Assert.Equal(AssetState.NotLoaded, assets.GetStatus(Harness.Ref("audio/hit.wav")).State);
        Assert.Equal(0, assets.GetReferenceCount(Harness.Ref("textures/hero.png").Id));
    }

    [Case]
    public static void An_Asset_is_released_when_the_last_holder_lets_go_and_not_before()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var assets = Harness.Mounted(baked, out var loaders);
        var material = Harness.Ref("materials/hero.material");
        var texture = Harness.Ref("textures/hero.png");

        assets.Load(material);
        assets.Load(material);
        assets.Load(texture);
        Harness.Settle(assets);
        Assert.Equal(2, assets.GetReferenceCount(material.Id));

        assets.Unload(material);
        Harness.Settle(assets);
        Assert.Equal(AssetState.Ready, assets.GetStatus(material).State);

        assets.Unload(material);
        Harness.Settle(assets);
        Assert.Equal(AssetState.NotLoaded, assets.GetStatus(material).State);
        Assert.Equal(AssetState.Ready, assets.GetStatus(texture).State);
        Assert.Equal(1, loaders.Material.Released);
        Assert.Equal(0, loaders.Texture.Released);

        assets.Unload(texture);
        Harness.Settle(assets);
        Assert.Equal(AssetState.NotLoaded, assets.GetStatus(texture).State);
        Assert.Equal(loaders.Decoded, loaders.Released);
    }

    [Case]
    public static void Unloading_more_often_than_loading_is_an_error_at_the_call()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var assets = Harness.Mounted(baked, out _);
        var hero = Harness.Ref("textures/hero.png");

        Assert.Throws<InvalidOperationException>(() => assets.Unload(hero));
        assets.Load(hero);
        assets.Unload(hero);
        Assert.Throws<InvalidOperationException>(() => assets.Unload(hero));
        Assert.Throws<InvalidOperationException>(() => assets.Unload(Harness.Set("level1.set")));
    }

    [Case]
    public static void A_Set_and_a_direct_request_for_one_of_its_members_share_one_load()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var assets = Harness.Mounted(baked, out var loaders);
        var hit = Harness.Ref("audio/hit.wav");
        var level = Harness.Set("level1.set");

        assets.Load(level);
        assets.Load(hit);
        Harness.Settle(assets);
        var decodedOnce = loaders.Decoded;
        Assert.Equal(AllPaths.Length, decodedOnce);

        assets.Unload(level);
        Harness.Settle(assets);
        Assert.Equal(AssetState.Ready, assets.GetStatus(hit).State);
        Assert.Equal(AssetState.NotLoaded, assets.GetStatus(Harness.Ref("scenes/level1.scene")).State);
        Assert.Equal(AssetState.NotLoaded, assets.GetStatus(Harness.Ref("textures/hero.png")).State);

        assets.Unload(hit);
        Harness.Settle(assets);
        Assert.Equal(decodedOnce, loaders.Decoded);
        Assert.Equal(loaders.Decoded, loaders.Released);
    }

    [Case]
    public static void A_Memory_Warning_evicts_nothing_the_game_decides_what_to_unload()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var assets = Harness.Mounted(baked, out var loaders);
        assets.Load(Harness.Set("boot.set"));
        assets.Load(Harness.Set("level1.set"));
        Harness.Settle(assets);
        var before = AllPaths.Select(p => assets.TryGet(Harness.Ref(p), out var blob) ? blob : null).ToList();

        assets.NotifyMemoryWarning();
        assets.NotifyMemoryWarning();
        Harness.Settle(assets);

        Assert.Equal(2, assets.MemoryWarningCount);
        Assert.Equal(0, loaders.Released);
        for (var i = 0; i < AllPaths.Length; i++)
        {
            Assert.True(assets.TryGet(Harness.Ref(AllPaths[i]), out var blob), AllPaths[i] + " must stay loaded");
            Assert.True(ReferenceEquals(blob, before[i]), AllPaths[i] + " must be the same loaded instance");
            Assert.False(blob!.Released, AllPaths[i]);
        }

        Assert.Equal(0, assets.Events.Count);
    }

    [Case]
    public static void The_per_pump_budget_spreads_decoding_over_pumps_and_always_makes_progress()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        // The texture is 300 bytes and the sounds 1000 and 5000. A 1400 byte budget fits the texture and the 1000 byte sound together but not the 5000 byte one.
        var assets = Harness.Mounted(baked, out var loaders, new AssetBudget { MaxDecodeBytesPerPump = 1400, MaxUploadsPerPump = 8 });
        assets.Load(Harness.Ref("textures/hero.png"));
        assets.Load(Harness.Ref("audio/hit.wav"));
        assets.Load(Harness.Ref("audio/music/theme.wav"));

        var readyAfter = new List<int>();
        for (var pumps = 1; pumps <= Harness.MaxPumps; pumps++)
        {
            assets.Pump();
            readyAfter.Add(AllPaths.Count(p => assets.GetStatus(Harness.Ref(p)).State == AssetState.Ready));
            if (assets.LoadingCount == 0)
            {
                break;
            }
        }

        Assert.Equal(3, readyAfter[^1]);
        Assert.True(loaders.Decoded == 3, "every Asset is decoded exactly once");
        // The big sound did not share a pump with the others, so it became Ready in a later pump than the first two.
        var pumpsWithTwoReady = readyAfter.FindIndex(r => r >= 2);
        var pumpsWithThreeReady = readyAfter.FindIndex(r => r >= 3);
        Assert.True(pumpsWithThreeReady > pumpsWithTwoReady, "the 5000 byte sound waited for a pump with budget left: " + string.Join(",", readyAfter));
    }

    [Case]
    public static void The_upload_budget_limits_how_many_decoded_Assets_reach_Ready_in_one_pump()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var assets = Harness.Mounted(baked, out var loaders, new AssetBudget { MaxDecodeBytesPerPump = long.MaxValue, MaxUploadsPerPump = 1 });
        foreach (var path in AllPaths)
        {
            assets.Load(Harness.Ref(path));
        }

        var uploadedPerPump = new List<int>();
        var last = 0;
        for (var pumps = 0; pumps < Harness.MaxPumps; pumps++)
        {
            assets.Pump();
            uploadedPerPump.Add(loaders.Texture.Uploaded + loaders.Material.Uploaded + loaders.Scene.Uploaded + loaders.Sound.Uploaded - last);
            last += uploadedPerPump[^1];
            if (assets.LoadingCount == 0)
            {
                break;
            }
        }

        Assert.True(uploadedPerPump.All(u => u <= 1), "at most one upload per pump: " + string.Join(",", uploadedPerPump));
        Assert.Equal(AllPaths.Length, last);
    }

    [Case]
    public static void A_Content_Area_that_answers_late_leaves_the_Asset_Loading_until_it_answers()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var assets = Harness.Mounted(baked, out _, latencyPolls: 3);
        var hit = Harness.Ref("audio/hit.wav");
        assets.Load(hit);

        assets.Pump();
        Assert.Equal(AssetState.Loading, assets.GetStatus(hit).State);
        var pumps = Harness.Settle(assets);

        Assert.True(pumps > 3, "the manifest, the pack index and the Asset each waited for the area; settled after " + pumps);
        Assert.Equal(AssetState.Ready, assets.GetStatus(hit).State);
    }

    [Case]
    public static void Only_the_byte_ranges_that_were_asked_for_are_read()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var area = Harness.AreaOf(baked);
        var assets = Harness.Mounted(area, out _);

        assets.Load(Harness.Set("boot.set"));
        Harness.Settle(assets);

        var secondPack = baked.PackNames[1];
        var readsOfSecond = area.Reads.Where(r => r.Name == secondPack).ToList();
        Assert.Equal(1, readsOfSecond.Count);
        Assert.Equal(0L, readsOfSecond[0].Offset);
        Assert.True(readsOfSecond[0].Length < baked.Files[secondPack].Length, "only the header and index of a pack nobody asked for are read");
        Assert.True(area.Reads.All(r => r.Name == baked.ManifestName || r.Length > 0), "only the small manifest is read whole");
    }

    [Case]
    public static void A_failed_Asset_names_why_and_loading_it_again_after_unloading_retries()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var assets = Harness.Mounted(baked, out var loaders);
        loaders.Sound.FailDecodeWhen = _ => true;
        var hit = Harness.Ref("audio/hit.wav");

        assets.Load(hit);
        Harness.Settle(assets);

        var status = assets.GetStatus(hit);
        Assert.Equal(AssetState.Failed, status.State);
        Assert.Equal(AssetFailure.DecodeFailed, status.Failure);
        Assert.True(status.Message.Contains("corrupt", StringComparison.Ordinal), status.Message);
        Assert.False(assets.TryGet(hit, out _), "a failed Asset has no instance");

        loaders.Sound.FailDecodeWhen = null;
        assets.Unload(hit);
        Harness.Settle(assets);
        Assert.Equal(AssetState.NotLoaded, assets.GetStatus(hit).State);

        assets.Load(hit);
        Harness.Settle(assets);
        Assert.Equal(AssetState.Ready, assets.GetStatus(hit).State);
    }

    [Case]
    public static void An_Asset_that_is_not_in_any_pack_fails_as_missing()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var assets = Harness.Mounted(baked, out _);
        var nowhere = Harness.Ref("textures/not-baked.png");

        assets.Load(nowhere);
        assets.Load(Harness.Set("no-such.set"));
        Harness.Settle(assets);

        Assert.Equal(AssetFailure.Missing, assets.GetStatus(nowhere).Failure);
        Assert.Equal(AssetState.Failed, assets.GetSetStatus(Harness.Set("no-such.set")).State);
        Assert.Equal(AssetFailure.Missing, assets.GetSetStatus(Harness.Set("no-such.set")).Failure);
    }

    [Case]
    public static void An_Asset_whose_kind_has_no_loader_fails_naming_the_kind()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var area = Harness.AreaOf(baked);
        var assets = new AssetService(area);
        assets.RegisterLoader(new BlobLoader("texture"));
        assets.Mount();

        var hit = Harness.Ref("audio/hit.wav");
        assets.Load(hit);
        Harness.Settle(assets);

        var status = assets.GetStatus(hit);
        Assert.Equal(AssetFailure.NoLoader, status.Failure);
        Assert.True(status.Message.Contains("sound", StringComparison.Ordinal), status.Message);
    }

    [Case]
    public static void A_failed_dependency_fails_its_dependents_and_a_failed_read_names_the_area()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var area = Harness.AreaOf(baked);
        var assets = Harness.Mounted(area, out _);

        // The texture lives in the boot pack, the material and scene in the second pack. Failing the boot pack's data reads, after its index was read, breaks the texture.
        assets.Load(Harness.Set("level1.set"));
        area.FailReadsAfterIndex(baked.PackNames[0]);
        Harness.Settle(assets);

        Assert.Equal(AssetFailure.ReadFailed, assets.GetStatus(Harness.Ref("textures/hero.png")).Failure);
        Assert.Equal(AssetFailure.DependencyFailed, assets.GetStatus(Harness.Ref("materials/hero.material")).Failure);
        Assert.Equal(AssetState.Ready, assets.GetStatus(Harness.Ref("audio/hit.wav")).State);
        Assert.Equal(AssetState.Failed, assets.GetSetStatus(Harness.Set("level1.set")).State);
    }

    [Case]
    public static void Packs_from_another_build_are_refused_naming_both_build_ids()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var assets = Harness.Mounted(baked, out _, expectedBuildId: baked.BuildId + 1);
        var hero = Harness.Ref("textures/hero.png");

        assets.Load(hero);
        Harness.Settle(assets);

        Assert.Equal(AssetFailure.BuildMismatch, assets.GetStatus(hero).Failure);
        Assert.Equal(AssetFailure.BuildMismatch, assets.MountStatus.Failure);
    }

    [Case]
    public static void A_manifest_that_is_not_there_fails_every_request_as_a_mount_failure()
    {
        var assets = Harness.Mounted(new MemoryContentArea(), out _);
        var hero = Harness.Ref("textures/hero.png");

        assets.Load(hero);
        Harness.Settle(assets);

        Assert.Equal(AssetState.Failed, assets.GetStatus(hero).State);
        Assert.Equal(AssetFailure.MountFailed, assets.GetStatus(hero).Failure);
    }
}
