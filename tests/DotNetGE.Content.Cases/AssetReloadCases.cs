using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>
/// Independent reload of Assets behind stable handles (ADR 0017, ADR 0004). The dev launcher bakes changed content again, puts the new files in the Content Area and
/// asks the Asset Service to reload what changed; the Asset stays Ready, its <see cref="AssetRef{T}"/> keeps working, a failed reload leaves the previous instance in place,
/// and what a Frame sees changes only at the pump at the start of the next one. The Oracle for the final state is a second service mounted fresh on the new content.
/// </summary>
public static class AssetReloadCases
{
    private const string Hero = "textures/hero.png";
    private const string HeroMaterial = "materials/hero.material";
    private const string Hit = "audio/hit.wav";
    private const string Theme = "audio/music/theme.wav";
    private const string Level = "scenes/level1.scene";

    /// <summary>Failing seeds, kept for ever as permanent regression cases.</summary>
    internal static readonly ulong[] RegressionSeeds = [];

    [Case]
    public static void A_reloaded_Asset_stays_Ready_behind_the_same_reference_and_takes_the_new_data()
    {
        var (area, assets, loaders) = MountedOver(Fixture.Request());
        var hero = Harness.Ref(Hero);
        assets.Load(hero);
        Harness.Settle(assets);
        Assert.True(assets.TryGet(hero, out var before));

        var states = new List<AssetState>();
        var events = ReloadAndSettle(assets, area, Edited((Hero, Fixture.Pattern(420, 99))), [hero.Id], states);

        Assert.True(states.All(s => s == AssetState.Ready), "the Asset never left Ready: " + string.Join(",", states));
        Assert.True(assets.TryGet(hero, out var after), "the same reference still resolves");
        Assert.False(ReferenceEquals(before, after), "the instance behind the reference is a new one");
        Assert.True(after!.Data.AsSpan().SequenceEqual(Fixture.Pattern(420, 99)), "the new instance holds the new bytes");
        Assert.True(before!.Released, "the replaced instance was released through its loader");
        Assert.False(after.Released, "the new instance is live");
        Assert.Equal(1, assets.GetReferenceCount(hero.Id));
        Assert.Equal(AssetState.Ready, assets.GetStatus(hero).State);
        Assert.Equal(2, loaders.Texture.Decoded);
        Assert.Equal(2, loaders.Texture.Uploaded);
        Assert.SequenceEqual([AssetReloadOutcome.Reloaded], events.Where(e => e.Id == hero.Id).Select(e => e.Reload));
        Assert.Equal(string.Empty, assets.GetReloadFailure(hero.Id));
    }

    [Case]
    public static void A_reload_that_cannot_decode_keeps_the_previous_instance_and_reports_why()
    {
        var (area, assets, loaders) = MountedOver(Fixture.Request());
        var hero = Harness.Ref(Hero);
        assets.Load(hero);
        Harness.Settle(assets);
        Assert.True(assets.TryGet(hero, out var before));

        loaders.Texture.FailDecodeWhen = data => data.Length == 420;
        var events = ReloadAndSettle(assets, area, Edited((Hero, Fixture.Pattern(420, 99))), [hero.Id]);

        Assert.True(assets.TryGet(hero, out var after));
        Assert.True(ReferenceEquals(before, after), "the previous instance is still the one behind the reference");
        Assert.False(before!.Released, "the previous instance was not released");
        Assert.Equal(AssetState.Ready, assets.GetStatus(hero).State);
        Assert.SequenceEqual([AssetReloadOutcome.Failed], events.Where(e => e.Id == hero.Id).Select(e => e.Reload));
        Assert.True(assets.GetReloadFailure(hero.Id).Contains("corrupt", StringComparison.Ordinal), assets.GetReloadFailure(hero.Id));

        // Fixing the source reloads it, and the failure is cleared.
        loaders.Texture.FailDecodeWhen = null;
        ReloadAndSettle(assets, area, Edited((Hero, Fixture.Pattern(430, 5))), [hero.Id]);
        Assert.True(assets.TryGet(hero, out var fixedUp));
        Assert.True(fixedUp!.Data.AsSpan().SequenceEqual(Fixture.Pattern(430, 5)));
        Assert.Equal(string.Empty, assets.GetReloadFailure(hero.Id));
    }

    [Case]
    public static void Reloading_an_Asset_nobody_holds_loads_nothing_and_a_later_load_reads_the_new_data()
    {
        var (area, assets, loaders) = MountedOver(Fixture.Request());
        var hit = Harness.Ref(Hit);

        var events = ReloadAndSettle(assets, area, Edited((Hit, Fixture.Pattern(1200, 4))), [hit.Id]);

        Assert.Equal(0, loaders.Decoded);
        Assert.Equal(0, events.Count(e => e.Id == hit.Id));
        Assert.Equal(AssetState.NotLoaded, assets.GetStatus(hit).State);

        assets.Load(hit);
        Harness.Settle(assets);
        Assert.True(assets.TryGet(hit, out var blob));
        Assert.True(blob!.Data.AsSpan().SequenceEqual(Fixture.Pattern(1200, 4)));
    }

    [Case]
    public static void A_reload_whose_files_cannot_be_read_fails_every_Asset_of_the_batch_and_keeps_them_all()
    {
        var (area, assets, _) = MountedOver(Fixture.Request());
        var hero = Harness.Ref(Hero);
        var hit = Harness.Ref(Hit);
        assets.Load(hero);
        assets.Load(hit);
        Harness.Settle(assets);
        Assert.True(assets.TryGet(hero, out var heroBefore));
        Assert.True(assets.TryGet(hit, out var hitBefore));

        // The new bake never arrived: the manifest is gone.
        area.Break();
        var events = ReloadAndSettle(assets, area, null, [hero.Id, hit.Id]);

        Assert.True(assets.TryGet(hero, out var heroAfter));
        Assert.True(assets.TryGet(hit, out var hitAfter));
        Assert.True(ReferenceEquals(heroBefore, heroAfter) && ReferenceEquals(hitBefore, hitAfter), "nothing was replaced");
        Assert.SequenceEqual([AssetReloadOutcome.Failed, AssetReloadOutcome.Failed], events.Where(e => e.Reload != AssetReloadOutcome.None).Select(e => e.Reload));
        Assert.True(assets.GetReloadFailure(hero.Id).Length > 0);
        Assert.Equal(AssetState.Ready, assets.GetStatus(hero).State);
    }

    [Case]
    public static void A_batch_of_reloads_becomes_visible_at_one_pump_even_when_the_budget_spreads_the_work()
    {
        var budget = new AssetBudget { MaxDecodeBytesPerPump = 1, MaxUploadsPerPump = 1 };
        var (area, assets, _) = MountedOver(Fixture.Request(), budget, latency: 2);
        var hero = Harness.Ref(Hero);
        var material = Harness.Ref(HeroMaterial);
        assets.Load(material);
        Harness.Settle(assets);
        var heroReferences = assets.GetReferenceCount(hero.Id);
        var materialReferences = assets.GetReferenceCount(material.Id);

        var newHero = Fixture.Pattern(300, 50);
        var newMaterial = Fixture.Bytes("a new hero material");
        PutIn(area, Edited((Hero, newHero), (HeroMaterial, newMaterial)));
        assets.Reload([hero.Id, material.Id]);

        var seen = new List<bool>();
        for (var pumps = 0; assets.IsReloading; pumps++)
        {
            Assert.True(pumps < Harness.MaxPumps, "the reload did not finish");
            assets.Pump();
            Assert.True(assets.TryGet(hero, out var h), "the sprite stays resolvable on every pump");
            Assert.True(assets.TryGet(material, out var m), "the material stays resolvable on every pump");
            var heroIsNew = h!.Data.AsSpan().SequenceEqual(newHero);
            var materialIsNew = m!.Data.AsSpan().SequenceEqual(newMaterial);
            Assert.True(heroIsNew == materialIsNew, "a Frame sees the old Assets or the new ones, never a mixture");
            seen.Add(heroIsNew);
        }

        Assert.True(seen.Count > 3, "the budget spread the work over several pumps, took " + seen.Count);
        Assert.True(seen[^1], "the last pump published the new Assets");
        Assert.True(seen.Take(seen.Count - 1).All(isNew => !isNew), "nothing was published before the last pump");
        Assert.Equal(heroReferences, assets.GetReferenceCount(hero.Id));
        Assert.Equal(materialReferences, assets.GetReferenceCount(material.Id));
    }

    [Case]
    public static void An_Asset_still_loading_when_its_reload_is_asked_for_ends_up_with_the_new_data()
    {
        var (area, assets, _) = MountedOver(Fixture.Request(), latency: 3);
        var hero = Harness.Ref(Hero);
        assets.Load(hero);
        assets.Pump();
        Assert.Equal(AssetState.Loading, assets.GetStatus(hero).State);

        var events = ReloadAndSettle(assets, area, Edited((Hero, Fixture.Pattern(333, 8))), [hero.Id]);

        Assert.Equal(AssetState.Ready, assets.GetStatus(hero).State);
        Assert.True(assets.TryGet(hero, out var blob));
        Assert.True(blob!.Data.AsSpan().SequenceEqual(Fixture.Pattern(333, 8)));
        Assert.Equal(1, assets.GetReferenceCount(hero.Id));
        Assert.True(events.All(e => e.Reload != AssetReloadOutcome.Failed));
    }

    [Case]
    public static void An_Asset_loaded_while_a_reload_is_under_way_reads_the_new_content()
    {
        var (area, assets, _) = MountedOver(Fixture.Request(), latency: 2);
        var hero = Harness.Ref(Hero);
        var hit = Harness.Ref(Hit);
        assets.Load(hero);
        Harness.Settle(assets);

        PutIn(area, Edited((Hero, Fixture.Pattern(310, 3)), (Hit, Fixture.Pattern(900, 6))));
        assets.Reload([hero.Id]);
        assets.Load(hit);
        for (var pumps = 0; (assets.IsReloading || assets.LoadingCount > 0) && pumps < Harness.MaxPumps; pumps++)
        {
            assets.Pump();
        }

        Assert.Equal(AssetState.Ready, assets.GetStatus(hit).State);
        Assert.True(assets.TryGet(hit, out var blob));
        Assert.True(blob!.Data.AsSpan().SequenceEqual(Fixture.Pattern(900, 6)), "the Asset asked for during the reload came from the new files");
        Assert.True(assets.TryGet(hero, out var heroBlob));
        Assert.True(heroBlob!.Data.AsSpan().SequenceEqual(Fixture.Pattern(310, 3)));
    }

    [Case]
    public static void A_second_reload_asked_for_at_any_moment_of_the_first_wins()
    {
        for (var pumpsBetween = 0; pumpsBetween <= 7; pumpsBetween++)
        {
            var (area, assets, _) = MountedOver(Fixture.Request(), latency: 1);
            var hero = Harness.Ref(Hero);
            assets.Load(hero);
            Harness.Settle(assets);

            PutIn(area, Edited((Hero, Fixture.Pattern(320, 1))));
            assets.Reload([hero.Id]);
            for (var i = 0; i < pumpsBetween; i++)
            {
                assets.Pump();
            }

            PutIn(area, Edited((Hero, Fixture.Pattern(340, 2))));
            assets.Reload([hero.Id]);
            for (var pumps = 0; (assets.IsReloading || assets.LoadingCount > 0) && pumps < Harness.MaxPumps; pumps++)
            {
                assets.Pump();
            }

            var because = " (second reload after " + pumpsBetween + " pumps)";
            Assert.False(assets.IsReloading, "the reload finished" + because);
            Assert.Equal(AssetState.Ready, assets.GetStatus(hero).State);
            Assert.True(assets.TryGet(hero, out var blob));
            Assert.True(blob!.Data.AsSpan().SequenceEqual(Fixture.Pattern(340, 2)), "the later edit is the one in place" + because);
            Assert.Equal(string.Empty, assets.GetReloadFailure(hero.Id));
            Assert.Equal(1, assets.GetReferenceCount(hero.Id));
        }
    }

    [Case]
    public static void An_Asset_the_new_content_no_longer_has_keeps_its_previous_instance_and_reports_why()
    {
        var (area, assets, _) = MountedOver(Fixture.Request());
        var hit = Harness.Ref(Hit);
        assets.Load(hit);
        Harness.Settle(assets);
        Assert.True(assets.TryGet(hit, out var before));

        var request = Fixture.Request();
        request.Sources.RemoveAll(s => s.Path == Hit);
        var events = ReloadAndSettle(assets, area, ContentBaker.Bake(request), [hit.Id]);

        Assert.True(assets.TryGet(hit, out var after));
        Assert.True(ReferenceEquals(before, after));
        Assert.False(before!.Released);
        Assert.SequenceEqual([AssetReloadOutcome.Failed], events.Where(e => e.Id == hit.Id).Select(e => e.Reload));
        Assert.True(assets.GetReloadFailure(hit.Id).Contains("no longer", StringComparison.Ordinal), assets.GetReloadFailure(hit.Id));
    }

    [Case]
    public static void A_failed_Asset_is_loaded_again_by_a_reload_that_fixes_it()
    {
        var (area, assets, loaders) = MountedOver(Fixture.Request());
        var hero = Harness.Ref(Hero);
        loaders.Texture.FailDecodeWhen = data => data.Length == 300;
        assets.Load(hero);
        Harness.Settle(assets);
        Assert.Equal(AssetState.Failed, assets.GetStatus(hero).State);

        loaders.Texture.FailDecodeWhen = null;
        ReloadAndSettle(assets, area, Edited((Hero, Fixture.Pattern(301, 1))), [hero.Id]);

        Assert.Equal(AssetState.Ready, assets.GetStatus(hero).State);
        Assert.True(assets.TryGet(hero, out var blob));
        Assert.True(blob!.Data.AsSpan().SequenceEqual(Fixture.Pattern(301, 1)));
    }

    [Case]
    public static void A_changed_Asset_Set_takes_its_new_members_and_lets_go_of_the_old_ones()
    {
        var (area, assets, _) = MountedOver(Fixture.Request());
        var boot = Harness.Set("boot.set");
        var hero = Harness.Ref(Hero);
        var hit = Harness.Ref(Hit);
        assets.Load(boot);
        Harness.Settle(assets);
        Assert.Equal(AssetState.Ready, assets.GetStatus(hero).State);
        Assert.Equal(AssetState.NotLoaded, assets.GetStatus(hit).State);

        var request = Fixture.Request();
        request.Sets[0] = new AssetSetSource("boot.set", "audio/hit.wav\n");
        ReloadAndSettle(assets, area, ContentBaker.Bake(request), [boot.Id]);

        Assert.Equal(AssetState.Ready, assets.GetStatus(hit).State);
        Assert.Equal(AssetState.NotLoaded, assets.GetStatus(hero).State);
        Assert.Equal(1, assets.GetReferenceCount(boot));

        assets.Unload(boot);
        Harness.Settle(assets);
        Assert.Equal(AssetState.NotLoaded, assets.GetStatus(hit).State);
    }

    [Case]
    public static void A_Game_shows_a_reloaded_Asset_only_at_the_pump_of_a_Frame()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var area = new TestArea(Harness.AreaOf(baked));
        using var game = new Game(Array.Empty<SystemDescriptor>(), new GameOptions { ContentArea = area });
        var assets = game.Assets!;
        new Loaders().RegisterAll(assets);
        var hero = Harness.Ref(Hero);
        assets.Load(hero);
        var frame = 0;
        for (; frame < 10 && assets.GetStatus(hero).State != AssetState.Ready; frame++)
        {
            game.Frame(FrameAt(frame), InputBatch.Empty);
        }

        Assert.True(assets.TryGet(hero, out var before));
        PutIn(area, Edited((Hero, Fixture.Pattern(350, 12))));
        assets.Reload([hero.Id]);
        Assert.True(assets.TryGet(hero, out var untouched) && ReferenceEquals(before, untouched), "nothing changes between Frames");

        for (var i = 0; i < 20 && assets.IsReloading; i++, frame++)
        {
            game.Frame(FrameAt(frame), InputBatch.Empty);
        }

        Assert.False(assets.IsReloading);
        Assert.True(assets.TryGet(hero, out var after));
        Assert.True(after!.Data.AsSpan().SequenceEqual(Fixture.Pattern(350, 12)));
    }

    [Case]
    public static void Reloading_matches_loading_fresh_from_the_new_content_under_random_edits_and_loads()
    {
        var seeds = new List<ulong>(RegressionSeeds);
        for (ulong seed = 1; seed <= 24; seed++)
        {
            seeds.Add(seed);
        }

        seeds.Add(CaseSeed.Use());
        foreach (var seed in seeds)
        {
            try
            {
                RunOracle(seed);
            }
            catch (Exception exception) when (exception is not InvalidOperationException)
            {
                throw new InvalidOperationException("oracle seed " + seed + ": " + exception.Message, exception);
            }
        }
    }

    private static void RunOracle(ulong seed)
    {
        var random = new SeededRandom(seed);
        var paths = Fixture.Sources().Select(s => s.Path).ToArray();
        var bytes = Fixture.Sources().ToDictionary(s => s.Path, s => s.Source);
        var budget = new AssetBudget { MaxDecodeBytesPerPump = random.NextInt(3) == 0 ? 1 : 100_000, MaxUploadsPerPump = 1 + random.NextInt(3) };
        var (area, assets, _) = MountedOver(Fixture.Request(), budget, latency: random.NextInt(3));
        var held = paths.ToDictionary(p => p, _ => 0);
        var where = "seed " + seed;

        void RandomHolds()
        {
            for (var n = random.NextInt(3); n > 0; n--)
            {
                var path = paths[random.NextInt(paths.Length)];
                if (held[path] > 0 && random.NextInt(2) == 0)
                {
                    assets.Unload(Harness.Ref(path));
                    held[path]--;
                }
                else
                {
                    assets.Load(Harness.Ref(path));
                    held[path]++;
                }
            }
        }

        RandomHolds();
        Harness.Settle(assets);
        for (var round = 0; round < 3; round++)
        {
            var changed = new List<AssetId>();
            foreach (var path in paths)
            {
                if (random.NextInt(2) == 0)
                {
                    bytes[path] = Fixture.Pattern(50 + random.NextInt(500), random.NextInt(250));
                    changed.Add(AssetId.FromPath(path));
                }
            }

            PutIn(area, BakeWith(bytes));
            if (changed.Count > 0)
            {
                assets.Reload(changed);
            }

            for (var steps = random.NextInt(5); steps > 0; steps--)
            {
                assets.Pump();
                RandomHolds();
            }
        }

        // The last random requests have not been applied yet, so pump once before asking whether anything is left to do.
        assets.Pump();
        for (var pumps = 0; (assets.IsReloading || assets.LoadingCount > 0) && pumps < Harness.MaxPumps; pumps++)
        {
            assets.Pump();
        }

        Assert.False(assets.IsReloading || assets.LoadingCount > 0, "settled, " + where);

        // The Oracle: a service mounted fresh on the final content and asked for the same things.
        var fresh = Harness.Mounted(BakeWith(bytes), out _);
        foreach (var path in paths)
        {
            for (var n = 0; n < held[path]; n++)
            {
                fresh.Load(Harness.Ref(path));
            }
        }

        Harness.Settle(fresh);
        foreach (var path in paths)
        {
            var id = AssetId.FromPath(path);
            var reference = Harness.Ref(path);
            var state = assets.GetStatus(reference);
            Assert.True(fresh.GetStatus(reference).State == state.State, path + " is " + state.State + " (" + state.Failure + ") and a fresh service has " + fresh.GetStatus(reference).State + ", held " + held[path] + ", reload failure: " + assets.GetReloadFailure(id));
            Assert.Equal(fresh.GetReferenceCount(id), assets.GetReferenceCount(id));
            Assert.Equal(fresh.TryGet(reference, out var expected), assets.TryGet(reference, out var actual));
            if (expected is not null)
            {
                Assert.True(expected.Data.AsSpan().SequenceEqual(actual!.Data), path + " holds the new bytes, " + where);
            }
        }
    }

    // ---- helpers ----

    private static FrameRequest FrameAt(int milliseconds) => new(TimeSpan.FromMilliseconds(milliseconds * 16), new SurfaceDescription(640, 360));

    private static (TestArea Area, AssetService Assets, Loaders Loaders) MountedOver(BakeRequest request, AssetBudget? budget = null, int latency = 0)
    {
        var area = new TestArea(Harness.AreaOf(ContentBaker.Bake(request), latency));
        var assets = Harness.Mounted(area, out var loaders, budget);
        Harness.Settle(assets);
        return (area, assets, loaders);
    }

    /// <summary>The fixture's content with some sources replaced.</summary>
    private static BakeResult Edited(params (string Path, byte[] Bytes)[] edits) => BakeWith(edits.ToDictionary(e => e.Path, e => e.Bytes));

    /// <summary>The fixture's content with the bytes of the sources named in <paramref name="bytes"/> replaced.</summary>
    private static BakeResult BakeWith(IReadOnlyDictionary<string, byte[]> bytes)
    {
        var request = Fixture.Request();
        for (var i = 0; i < request.Sources.Count; i++)
        {
            var old = request.Sources[i];
            if (bytes.TryGetValue(old.Path, out var replacement))
            {
                request.Sources[i] = new ContentSource(old.Path, replacement, old.Kind, old.DataDependencies, old.ReferenceDependencies, old.Fragment);
            }
        }

        return ContentBaker.Bake(request);
    }

    private static void PutIn(TestArea area, BakeResult baked)
    {
        foreach (var file in baked.Files)
        {
            area.Add(file.Key, file.Value);
        }
    }

    /// <summary>Puts the new bake into the area, asks for the reload and pumps until nothing is loading or reloading; returns every event published on the way.</summary>
    private static List<AssetEvent> ReloadAndSettle(AssetService assets, TestArea area, BakeResult? baked, IReadOnlyCollection<AssetId> changed, List<AssetState>? heroStates = null)
    {
        if (baked is not null)
        {
            PutIn(area, baked);
        }

        assets.Reload(changed);
        var events = new List<AssetEvent>();
        for (var pumps = 0; pumps < Harness.MaxPumps; pumps++)
        {
            assets.Pump();
            events.AddRange(assets.Events);
            heroStates?.Add(assets.GetStatus(Harness.Ref(Hero)).State);
            if (!assets.IsReloading && assets.LoadingCount == 0)
            {
                return events;
            }
        }

        throw new InvalidOperationException("the reload did not finish in " + Harness.MaxPumps + " pumps");
    }

    /// <summary>A Content Area the Cases can put new files into, as the launcher does, or break.</summary>
    private sealed class TestArea : IContentArea
    {
        private MemoryContentArea _current;

        public TestArea(MemoryContentArea current)
        {
            _current = current;
        }

        public void Add(string name, byte[] data) => _current.Add(name, data);

        public void Break() => _current = new MemoryContentArea();

        public IContentRead Read(string name, long offset, int length) => _current.Read(name, offset, length);
    }
}
