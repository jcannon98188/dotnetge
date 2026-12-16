using System;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Systems;

namespace DotNetGE.Animation.Cases;

/// <summary>Bakes Sprite Clip authoring text, as the content build does.</summary>
internal sealed class SpriteClipImporter : IAssetImporter
{
    public string Kind => SpriteClipFormat.Kind;

    public int Version => 1;

    public byte[] Import(ImportContext context) => SpriteClipFormat.BakeText(Encoding.UTF8.GetString(context.Source));
}

/// <summary>One Animation Event as a Case saw it: the Frame it was raised in (1 for the first) and what it says.</summary>
internal readonly record struct Raised(long Frame, int Id, Entity Entity);

/// <summary>
/// A headless Game that runs the animation System over clips baked by the content baker from their authoring text, mounted and loaded by the Asset Service. Time moves in steps of 1/64 second, which a
/// double and a <see cref="TimeSpan"/> both hold exactly, so a Case can say which Frame a marker falls in and be right to the tick.
/// </summary>
internal sealed class AnimationRig : IDisposable
{


    private readonly Holder _holder = new();
    private long _ticks;

    public AnimationRig(params (string Path, string Text)[] clips)
    {
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0" };
        request.Importers.Add(new SpriteClipImporter());
        foreach (var (path, text) in clips)
        {
            request.Sources.Add(new ContentSource(path, Encoding.UTF8.GetBytes(text), SpriteClipFormat.Kind));
        }

        var area = new MemoryContentArea();
        foreach (var file in ContentBaker.Bake(request).Files)
        {
            area.Add(file.Key, file.Value);
        }

        var systems = AnimationSystems.Create(
            () => _holder.Game?.Assets,
            () => _holder.Game!.Services.Get<TimeService>().Delta,
            () => _holder.Game!.Services.Get<TimeService>().FrameCount);
        Systems = systems;
        Game = new Game(systems, new GameOptions { ContentArea = area });
        _holder.Game = Game;
        Game.Assets!.RegisterLoader(new SpriteClipLoader());
        Settle();
    }

    private sealed class Holder
    {
        public Game? Game;
    }

    public Game Game { get; }

    public IReadOnlyList<SystemDescriptor> Systems { get; }

    public World World => Game.World;

    /// <summary>The number of Frames run so far.</summary>
    public long Frames => Game.Services.Get<TimeService>().FrameCount;

    public static AssetRef<SpriteClip> Ref(string path) => new(AssetId.FromPath(path));

    public void Load(string path)
    {
        Game.Assets!.Load(Ref(path));
        Settle();
    }

    public void Settle()
    {
        for (var pumps = 0; pumps < 200; pumps++)
        {
            Game.Assets!.Pump();
            if (Game.Assets.LoadingCount == 0 && Game.Assets.IsMountSettled)
            {
                return;
            }
        }

        throw new InvalidOperationException("the Asset Service never finished loading");
    }

    /// <summary>Spawns an Entity that animates <paramref name="clip"/> and, unless <paramref name="withSprite"/> is false, carries a Sprite that shows nothing yet.</summary>
    public Entity Spawn(string clip, bool withSprite = true, float speed = 1f)
    {
        var entity = World.Create();
        var animator = SpriteAnimator.Create(Ref(clip));
        animator.Speed = speed;
        World.Add(entity, animator);
        if (withSprite)
        {
            World.Add(entity, Sprite.Create(default));
        }

        return entity;
    }

    /// <summary>Runs one Frame <paramref name="steps"/> steps of 1/64 second after the previous one (the first Frame has no previous, so its elapsed time is zero whatever it is given).</summary>
    public IReadOnlyList<AnimationEvent> Step(int steps = 1)
    {
        _ticks += steps * (TimeSpan.TicksPerSecond / 64);
        Game.Frame(new FrameRequest(TimeSpan.FromTicks(_ticks), new SurfaceDescription(640, 360)), InputBatch.Empty);
        return AnimationEvents.Of(World);
    }

    /// <summary>Runs <paramref name="frames"/> Frames of one step each and returns the events they raised, in order.</summary>
    public List<Raised> Run(int frames)
    {
        var raised = new List<Raised>();
        for (var i = 0; i < frames; i++)
        {
            raised.AddRange(Frame(1));
        }

        return raised;
    }

    /// <summary>Runs one Frame <paramref name="steps"/> steps after the previous one and returns the events it raised.</summary>
    public List<Raised> Frame(int steps)
    {
        var raised = new List<Raised>();
        foreach (var e in Step(steps))
        {
            raised.Add(new Raised(e.Frame, e.Id, e.Entity));
        }

        return raised;
    }

    public Sprite SpriteOf(Entity entity) => World.Get<Sprite>(entity);

    public ref SpriteAnimator AnimatorOf(Entity entity) => ref World.Get<SpriteAnimator>(entity);

    public void Dispose() => Game.Dispose();
}
