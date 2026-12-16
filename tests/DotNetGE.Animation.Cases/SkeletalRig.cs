using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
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

        IReadOnlyList<SystemDescriptor> systems =
        [
            .. TransformSystems.Create(),
            .. SkeletalAnimationSystems.Create(
                () => _holder.Game?.Assets,
                () => _holder.Game!.Services.Get<TimeService>().Delta),
        ];
        Game = new Game(systems, new GameOptions { ContentArea = area });
        _holder.Game = Game;
        Game.Assets!.RegisterLoader(new SkeletonLoader());
        Game.Assets.RegisterLoader(new AnimationClipLoader());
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
        Game.Assets!.Load(SkeletonRef());
        foreach (var name in _clips.Keys)
        {
            Game.Assets.Load(ClipRef(name));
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
        World.Add(entity, clip is null ? Animator.Create(SkeletonRef()) : Animator.Create(SkeletonRef(), ClipRef(clip)));
        return entity;
    }

    /// <summary>Runs one Frame <paramref name="steps"/> steps of 1/64 second after the previous one (the first Frame has no previous, so its elapsed time is zero).</summary>
    public void Step(int steps = 1)
    {
        _ticks += steps * (TimeSpan.TicksPerSecond / 64);
        Game.Frame(new FrameRequest(TimeSpan.FromTicks(_ticks), new SurfaceDescription(640, 360)), InputBatch.Empty);
    }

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
