using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>
/// Random Load and Unload sequences over random content, run against the real Asset Service (over baked packs) and a naive reference model (ADR 0020).
/// CI uses fixed seeds on every commit plus the Case's own seed; a failure names the seed and the step so it can be replayed.
/// </summary>
public static class AssetSetModelCases
{
    /// <summary>Failing seeds, kept for ever as permanent regression cases: add a seed here when a run finds a bug, with a comment saying what it found.</summary>
    internal static readonly ulong[] RegressionSeeds = [];

    private const int FixedSeeds = 24;
    private const int Steps = 260;

    [Case]
    public static void Asset_Sets_match_a_naive_reference_model_under_random_load_and_unload_sequences()
    {
        var seeds = new List<ulong>(RegressionSeeds);
        for (ulong seed = 1; seed <= FixedSeeds; seed++)
        {
            seeds.Add(seed);
        }

        seeds.Add(CaseSeed.Use());

        foreach (var seed in seeds)
        {
            Run(seed);
        }
    }

    [Case]
    public static void The_model_comparison_notices_an_Asset_that_is_released_too_early()
    {
        var content = Generate(7);
        var service = MountBlob(content, new SeededRandom(7), out var loaders);
        var model = new Model(content);
        var first = content.Paths[0];

        service.Load(Harness.Ref(first));
        model.Load(first);
        Harness.Settle(service);
        Assert.Null(Compare(content, model, service, loaders));

        // Break the invariant behind the service's back: the model thinks the Asset is still wanted.
        service.Unload(Harness.Ref(first));
        Harness.Settle(service);
        Assert.NotNull(Compare(content, model, service, loaders));
    }

    private sealed class Content
    {
        public List<string> Paths { get; } = [];

        public Dictionary<string, List<string>> DataDependencies { get; } = [];

        public Dictionary<string, List<string>> ReferenceDependencies { get; } = [];

        public Dictionary<string, List<string>> SetRoots { get; } = [];

        public BakeResult Baked { get; set; } = null!;
    }

    private sealed class Model
    {
        private readonly Content _content;
        private readonly Dictionary<string, int> _assets = [];
        private readonly Dictionary<string, int> _sets = [];

        public Model(Content content)
        {
            _content = content;
        }

        public int AssetCount(string path) => _assets.TryGetValue(path, out var c) ? c : 0;

        public int SetCount(string set) => _sets.TryGetValue(set, out var c) ? c : 0;

        public void Load(string path) => _assets[path] = AssetCount(path) + 1;

        public void Unload(string path) => _assets[path] = AssetCount(path) - 1;

        public void LoadSet(string set) => _sets[set] = SetCount(set) + 1;

        public void UnloadSet(string set) => _sets[set] = SetCount(set) - 1;

        /// <summary>Every Asset somebody holds: asked for directly, in a requested Set (with everything the Set refers to), or needed as data by one of those.</summary>
        public HashSet<string> Alive()
        {
            var held = new HashSet<string>();
            foreach (var (path, count) in _assets)
            {
                if (count > 0)
                {
                    held.Add(path);
                }
            }

            foreach (var (set, count) in _sets)
            {
                if (count > 0)
                {
                    foreach (var member in Closure(_content.SetRoots[set], includeReferences: true))
                    {
                        held.Add(member);
                    }
                }
            }

            return Closure(held, includeReferences: false);
        }

        public HashSet<string> Closure(IEnumerable<string> roots, bool includeReferences)
        {
            var seen = new HashSet<string>();
            var pending = new Stack<string>(roots);
            while (pending.Count > 0)
            {
                var path = pending.Pop();
                if (!seen.Add(path))
                {
                    continue;
                }

                foreach (var dependency in _content.DataDependencies[path])
                {
                    pending.Push(dependency);
                }

                if (includeReferences)
                {
                    foreach (var dependency in _content.ReferenceDependencies[path])
                    {
                        pending.Push(dependency);
                    }
                }
            }

            return seen;
        }
    }

    private static Content Generate(ulong seed)
    {
        var random = new SeededRandom(seed * 7919 + 13);
        var content = new Content();
        var count = 8 + random.NextInt(8);
        for (var i = 0; i < count; i++)
        {
            content.Paths.Add("n/" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture) + ".bin");
        }

        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0" };
        request.Importers.Add(new TestImporter("blob"));
        for (var i = 0; i < count; i++)
        {
            var path = content.Paths[i];
            var data = new List<string>();
            var references = new List<string>();
            for (var d = random.NextInt(3); d > 0 && i > 0; d--)
            {
                var dependency = content.Paths[random.NextInt(i)];
                if (!data.Contains(dependency))
                {
                    data.Add(dependency);
                }
            }

            if (random.NextInt(3) == 0)
            {
                // References may point anywhere, even forwards or to themselves: they are not ordering constraints.
                references.Add(content.Paths[random.NextInt(count)]);
            }

            content.DataDependencies[path] = data;
            content.ReferenceDependencies[path] = references;
            request.Sources.Add(new ContentSource(path, Fixture.Pattern(10 + (i * 7), i), "blob", data, references));
        }

        var sets = 3 + random.NextInt(3);
        for (var s = 0; s < sets; s++)
        {
            var roots = new List<string>();
            for (var r = 1 + random.NextInt(3); r > 0; r--)
            {
                var root = content.Paths[random.NextInt(count)];
                if (!roots.Contains(root))
                {
                    roots.Add(root);
                }
            }

            var name = "s" + s + ".set";
            content.SetRoots[name] = roots;
            request.Sets.Add(new AssetSetSource(name, string.Join("\n", roots)));
        }

        request.BootSet = "s0.set";
        request.MaxPackBytes = 120;
        content.Baked = ContentBaker.Bake(request);
        return content;
    }

    private static void Run(ulong seed)
    {
        var content = Generate(seed);
        var random = new SeededRandom(seed);
        var service = MountBlob(content, random, out var loaders);
        var model = new Model(content);
        var readyInstances = new Dictionary<string, Blob>();
        var log = new StringBuilder();

        for (var step = 0; step < Steps; step++)
        {
            var operation = DescribeAndApply(random, content, model, service, out var description);
            log.Clear().Append("[seed ").Append(seed).Append("] step ").Append(step).Append(": ").Append(description);

            if (operation == Operation.Pump)
            {
                var problem = Compare(content, model, service, loaders, readyInstances, settled: false);
                if (problem is not null)
                {
                    Assert.Fail(log + " -> " + problem);
                }
            }
        }

        // Let everything settle, then compare exactly.
        Harness.Settle(service);
        var final = Compare(content, model, service, loaders, readyInstances, settled: true);
        if (final is not null)
        {
            Assert.Fail("[seed " + seed + "] after settling -> " + final);
        }

        // Releasing everything that is still held leaves nothing loaded and nothing leaked.
        foreach (var path in content.Paths)
        {
            while (model.AssetCount(path) > 0)
            {
                service.Unload(Harness.Ref(path));
                model.Unload(path);
            }
        }

        foreach (var set in content.SetRoots.Keys)
        {
            while (model.SetCount(set) > 0)
            {
                service.Unload(Harness.Set(set));
                model.UnloadSet(set);
            }
        }

        Harness.Settle(service);
        var empty = Compare(content, model, service, loaders, readyInstances, settled: true);
        if (empty is not null || loaders.Decoded != loaders.Released)
        {
            Assert.Fail("[seed " + seed + "] after releasing everything -> " + (empty ?? "decoded " + loaders.Decoded + " but released " + loaders.Released));
        }
    }

    private static AssetService MountBlob(Content content, SeededRandom random, out Loaders loaders)
    {
        var budget = new AssetBudget { MaxDecodeBytesPerPump = 20 + random.NextInt(200), MaxUploadsPerPump = 1 + random.NextInt(4) };
        var area = Harness.AreaOf(content.Baked, random.NextInt(3));
        var service = new AssetService(area, budget);
        loaders = new Loaders();
        service.RegisterLoader(loaders.Blob);
        service.Mount();
        return service;
    }

    private enum Operation
    {
        Request,
        Pump,
    }

    private static Operation DescribeAndApply(SeededRandom random, Content content, Model model, AssetService service, out string description)
    {
        var roll = random.NextInt(100);
        if (roll < 30)
        {
            var path = content.Paths[random.NextInt(content.Paths.Count)];
            service.Load(Harness.Ref(path));
            model.Load(path);
            description = "Load " + path;
            return Operation.Request;
        }

        if (roll < 48)
        {
            var held = content.Paths.Where(p => model.AssetCount(p) > 0).ToList();
            if (held.Count > 0)
            {
                var path = held[random.NextInt(held.Count)];
                service.Unload(Harness.Ref(path));
                model.Unload(path);
                description = "Unload " + path;
                return Operation.Request;
            }
        }

        if (roll < 62)
        {
            var set = content.SetRoots.Keys.ElementAt(random.NextInt(content.SetRoots.Count));
            service.Load(Harness.Set(set));
            model.LoadSet(set);
            description = "Load " + set;
            return Operation.Request;
        }

        if (roll < 76)
        {
            var held = content.SetRoots.Keys.Where(s => model.SetCount(s) > 0).ToList();
            if (held.Count > 0)
            {
                var set = held[random.NextInt(held.Count)];
                service.Unload(Harness.Set(set));
                model.UnloadSet(set);
                description = "Unload " + set;
                return Operation.Request;
            }
        }

        if (roll < 80)
        {
            service.NotifyMemoryWarning();
            description = "MemoryWarning";
            return Operation.Request;
        }

        service.Pump();
        description = "Pump";
        return Operation.Pump;
    }

    private static string? Compare(Content content, Model model, AssetService service, Loaders loaders) =>
        Compare(content, model, service, loaders, new Dictionary<string, Blob>(), settled: true);

    /// <summary>
    /// Returns what differs between the service and the model, or null. After a pump nothing may be Ready that nobody holds (an Asset is released as soon as its
    /// last holder lets go) and an Asset that was Ready and is still held must still be the same instance (nothing is evicted); once settled every held Asset is Ready.
    /// </summary>
    private static string? Compare(Content content, Model model, AssetService service, Loaders loaders, Dictionary<string, Blob> readyInstances, bool settled)
    {
        var alive = model.Alive();
        foreach (var path in content.Paths)
        {
            var reference = Harness.Ref(path);
            if (service.GetReferenceCount(reference.Id) != model.AssetCount(path))
            {
                return $"{path}: reference count {service.GetReferenceCount(reference.Id)} but the model says {model.AssetCount(path)}";
            }

            var status = service.GetStatus(reference);
            if (status.State == AssetState.Failed)
            {
                return $"{path}: failed with {status}";
            }

            var isAlive = alive.Contains(path);
            if (!isAlive && status.State != AssetState.NotLoaded)
            {
                return $"{path}: nobody holds it but it is {status.State}";
            }

            if (isAlive && settled && status.State != AssetState.Ready)
            {
                return $"{path}: held, but {status.State} after everything settled";
            }

            service.TryGet(reference, out var blob);
            if (isAlive && readyInstances.TryGetValue(path, out var earlier) && !ReferenceEquals(earlier, blob))
            {
                return $"{path}: it was Ready and is still held, but it was evicted or replaced";
            }

            if (status.State == AssetState.Ready)
            {
                if (blob is null || !blob.Data.AsSpan().SequenceEqual(Fixture.Pattern(blob.Data.Length, content.Paths.IndexOf(path))))
                {
                    return $"{path}: the loaded bytes are not the baked bytes";
                }

                readyInstances[path] = blob;
            }
            else
            {
                readyInstances.Remove(path);
            }
        }

        foreach (var set in content.SetRoots.Keys)
        {
            var status = service.GetSetStatus(Harness.Set(set));
            if (service.GetReferenceCount(Harness.Set(set)) != model.SetCount(set))
            {
                return $"{set}: reference count {service.GetReferenceCount(Harness.Set(set))} but the model says {model.SetCount(set)}";
            }

            if (settled && model.SetCount(set) > 0 && status.State != AssetState.Ready)
            {
                return $"{set}: requested, but {status} after everything settled";
            }
        }

        if (settled)
        {
            var ready = content.Paths.Count(p => service.GetStatus(Harness.Ref(p)).State == AssetState.Ready);
            if (loaders.Decoded - loaders.Released != ready)
            {
                return $"{ready} Assets are Ready but {loaders.Decoded} were decoded and {loaders.Released} released";
            }
        }

        return null;
    }
}
