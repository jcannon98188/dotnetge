using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Systems;
using DotNetGE.Transforms;

namespace DotNetGE.Animation.Cases;

/// <summary>Bakes assets that are already in their baked form: the Case builds the clip with its own code, and the content baker only has to store the bytes under the kind.</summary>
internal sealed class BakedBytesImporter(string kind) : IAssetImporter
{
    public string Kind => kind;

    public int Version => 1;

    public byte[] Import(ImportContext context) => context.Source;
}

/// <summary>
/// A headless Game that runs the Transform Systems and the skeletal animation System over a skeleton and clips that are baked by the content baker, mounted and loaded by the Asset Service. Time moves in
/// steps of 1/64 second, which a double and a <see cref="TimeSpan"/> both hold exactly, so a Case knows the playback time of every Frame to the tick.
/// </summary>
internal sealed class SkeletalRig : IDisposable
{
    public const string SkeletonPath = "rigs/sample.skeleton";

    private readonly Holder _holder = new();
    private readonly Dictionary<string, SampleClip> _clips = [];
    private long _ticks;

    private readonly SampleSkeleton? _sample;
    private readonly AssetRef<Skeleton> _skeleton = SkeletonRef();
    private readonly List<AssetRef<AnimationClip>> _baked = [];

    public SkeletalRig(SampleSkeleton skeleton, params (string Name, SampleClip Clip)[] clips)
        : this(skeleton.Skeleton, skeleton, clips)
    {
    }

    /// <summary>A rig over a skeleton with no clips, which poses at rest (the IK Cases drive it with constraints).</summary>
    public SkeletalRig(Skeleton skeleton)
        : this(skeleton, null, [])
    {
    }

    private SkeletalRig(Skeleton skeleton, SampleSkeleton? sample, (string Name, SampleClip Clip)[] clips)
    {
        _sample = sample;
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0" };
        request.Importers.Add(new BakedBytesImporter(SkeletonFormat.Kind));
        request.Importers.Add(new BakedBytesImporter(AnimationClipFormat.Kind));
        request.Sources.Add(new ContentSource(SkeletonPath, SkeletonFormat.Encode(skeleton), SkeletonFormat.Kind));
        foreach (var (name, clip) in clips)
        {
            _clips[name] = clip;
            request.Sources.Add(new ContentSource(PathOf(name), AnimationClipFormat.Encode(clip.Build(sample!)), AnimationClipFormat.Kind));
        }

        var area = new MemoryContentArea();
        foreach (var file in ContentBaker.Bake(request).Files)
        {
            area.Add(file.Key, file.Value);
        }

        Game = Start(area);
        Settle();
    }

    private Game Start(MemoryContentArea area)
    {
        IReadOnlyList<SystemDescriptor> systems =
        [
            .. TransformSystems.Create(),
            .. SkeletalAnimationSystems.Create(
                () => _holder.Game?.Assets,
                () => _holder.Game!.Services.Get<TimeService>().Delta),
        ];
        var game = new Game(systems, new GameOptions { ContentArea = area });
        _holder.Game = game;
        game.Assets!.RegisterLoader(new SkeletonLoader());
        game.Assets.RegisterLoader(new AnimationClipLoader());
        return game;
    }

    /// <summary>
    /// A rig over a glTF model baked by the content baker (the glTF importers, with <paramref name="settings"/>): the skeleton called <paramref name="skeleton"/> and the clips called <paramref name="clips"/>,
    /// mounted and loaded the way a Game would. <see cref="Spawn(AssetRef{AnimationClip})"/> spawns an Entity of that skeleton.
    /// </summary>
    public static SkeletalRig Baked(string path, byte[] model, GltfImportSettings? settings, string skeleton, params string[] clips)
    {
        var baked = GltfRig.Bake(path, model, new MemoryFiles(), null, settings);
        var area = new MemoryContentArea();
        foreach (var file in baked)
        {
            area.Add(file.Key, file.Value);
        }

        return new SkeletalRig(area, GltfRig.SkeletonRef(path, skeleton), [.. clips.Select(c => GltfRig.ClipRef(path, c))]);
    }

    private SkeletalRig(MemoryContentArea area, AssetRef<Skeleton> skeleton, AssetRef<AnimationClip>[] clips)
    {
        _skeleton = skeleton;
        _baked.AddRange(clips);
        Game = Start(area);
        Settle();
    }

    private sealed class Holder
    {
        public Game? Game;
    }

    public SampleSkeleton Sample => _sample ?? throw new InvalidOperationException("the rig was made from a skeleton, not the sample skeleton");

    public Game Game { get; }

    public World World => Game.World;

    public static string PathOf(string clip) => $"rigs/{clip}.clip";

    public static AssetRef<Skeleton> SkeletonRef() => new(AssetId.FromPath(SkeletonPath));

    public static AssetRef<AnimationClip> ClipRef(string clip) => new(AssetId.FromPath(PathOf(clip)));

    public SampleClip ClipData(string name) => _clips[name];

    public void Settle()
    {
        Game.Assets!.Load(_skeleton);
        foreach (var name in _clips.Keys)
        {
            Game.Assets.Load(ClipRef(name));
        }

        foreach (var clip in _baked)
        {
            Game.Assets.Load(clip);
        }

        for (var pumps = 0; pumps < 200; pumps++)
        {
            Game.Assets.Pump();
            if (Game.Assets.LoadingCount == 0 && Game.Assets.IsMountSettled)
            {
                return;
            }
        }

        throw new InvalidOperationException("the Asset Service never finished loading");
    }

    /// <summary>Spawns the root Entity of a skeleton at the origin, playing <paramref name="clip"/> (when given) in its first slot.</summary>
    public Entity Spawn(string? clip = null)
    {
        var entity = World.Create();
        World.Add(entity, LocalTransform.Identity);
        World.Add(entity, clip is null ? Animator.Create(_skeleton) : Animator.Create(_skeleton, ClipRef(clip)));
        return entity;
    }

    /// <summary>Spawns the root Entity of the rig's skeleton at the origin, playing <paramref name="clip"/> in its first slot.</summary>
    public Entity Spawn(AssetRef<AnimationClip> clip)
    {
        var entity = World.Create();
        World.Add(entity, LocalTransform.Identity);
        World.Add(entity, Animator.Create(_skeleton, clip));
        return entity;
    }

    /// <summary>Runs one Frame <paramref name="steps"/> steps of 1/64 second after the previous one (the first Frame has no previous, so its elapsed time is zero).</summary>
    public void Step(int steps = 1)
    {
        _ticks += steps * (TimeSpan.TicksPerSecond / 64);
        Game.Frame(new FrameRequest(TimeSpan.FromTicks(_ticks), new SurfaceDescription(640, 360)), InputBatch.Empty);
    }

    /// <summary>Replaces the World with the one <paramref name="snapshot"/> holds (only before the first Frame, as <see cref="Hosting.Game.RestoreWorld"/> says): the rig then runs on from that World with time starting over.</summary>
    public void Restore(Snapshot snapshot) =>
        Game.RestoreWorld(
            snapshot,
            [LocalTransform.Descriptor, WorldTransform.Descriptor, PreviousWorldTransform.Descriptor, Interpolated.Descriptor, .. DotNetGE.Animation.GeneratedComponents.All]);

    public SkeletonPose PoseOf(Entity entity)
    {
        if (!Poses.Of(World).TryGet(entity, out var pose))
        {
            throw new InvalidOperationException("the Entity has no pose");
        }

        return pose;
    }

    public void Dispose() => Game.Dispose();
}
