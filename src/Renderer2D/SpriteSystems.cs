using System;
using System.Collections.Generic;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Systems;
using DotNetGE.Transforms;

namespace DotNetGE.Renderer2D;

/// <summary>
/// The 2D Renderer as an ordinary Render System (ADR 0010). It reads the Cameras and Sprites of the World, blends the Transform of every Interpolated sprite between its last two Fixed Updates by the
/// Interpolation Alpha, and has the <see cref="SpriteRenderer"/> draw them into the target. A Game registers the descriptors returned by <see cref="Create"/> next to the Transform Systems.
/// </summary>
[UnstableApi]
public static class SpriteSystems
{
    /// <summary>The name of the System <see cref="Create"/> returns.</summary>
    public const string DrawSystemName = "DotNetGE.Renderer2D.DrawSprites";

    /// <summary>
    /// Makes the Render System. <paramref name="interpolationAlpha"/> gives the Interpolation Alpha of the frame (the Time Service's) and <paramref name="target"/> the texture to draw into, or
    /// <c>null</c> when there is none this frame (a minimized window), in which case nothing is drawn. The System is Exclusive: it records into the Device, which one System at a time may use.
    /// </summary>
    public static IReadOnlyList<SystemDescriptor> Create(SpriteRenderer renderer, AssetService assets, Func<double> interpolationAlpha, Func<SpriteRenderTarget?> target)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(interpolationAlpha);
        ArgumentNullException.ThrowIfNull(target);
        var cameras = new List<SpriteCameraInput>();
        var sprites = new List<SpriteCandidate>();
        var maps = new List<TilemapCandidate>();
        return
        [
            new SystemDescriptor(
                DrawSystemName,
                Phase.Render,
                (world, _) =>
                {
                    var drawInto = target();
                    if (drawInto is not { } texture)
                    {
                        return;
                    }

                    Gather(world, assets, (float)interpolationAlpha(), cameras, sprites, maps);
                    if (cameras.Count == 0)
                    {
                        return;
                    }

                    var encoder = renderer.Device.CreateCommandEncoder("sprites");
                    renderer.Record(
                        encoder,
                        texture,
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(cameras),
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(sprites),
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(maps));
                    encoder.Finish();
                    renderer.Device.Queue.Submit(encoder);
                },
                reads: [Camera.Descriptor, Sprite.Descriptor, Tilemap.Descriptor, WorldTransform.Descriptor, PreviousWorldTransform.Descriptor, Interpolated.Descriptor],
                isExclusive: true),
        ];
    }

    /// <summary>
    /// Reads the cameras and the loaded sprites out of <paramref name="world"/>. An Entity with a <see cref="Camera"/> or a <see cref="Sprite"/> needs a <see cref="WorldTransform"/> to count. The
    /// Transform of an Entity tagged <see cref="Interpolated"/> whose previous Transform is set is the blend of the two by <paramref name="alpha"/>; every other Entity is drawn where it is.
    /// </summary>
    public static void Gather(World world, AssetService assets, float alpha, List<SpriteCameraInput> cameras, List<SpriteCandidate> sprites) =>
        Gather(world, assets, alpha, cameras, sprites, new List<TilemapCandidate>());

    /// <summary>The same, and the loaded <see cref="Tilemap"/>s too (an Entity with one needs a <see cref="WorldTransform"/> as well).</summary>
    public static void Gather(World world, AssetService assets, float alpha, List<SpriteCameraInput> cameras, List<SpriteCandidate> sprites, List<TilemapCandidate> maps)
    {
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(cameras);
        ArgumentNullException.ThrowIfNull(sprites);
        cameras.Clear();
        sprites.Clear();
        maps.Clear();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(WorldTransform.Descriptor))
            {
                continue;
            }

            var hasCamera = archetype.Has(Camera.Descriptor);
            var hasSprite = archetype.Has(Sprite.Descriptor);
            var hasMap = archetype.Has(Tilemap.Descriptor);
            if (!hasCamera && !hasSprite && !hasMap)
            {
                continue;
            }

            var interpolates = archetype.Has(Interpolated.Descriptor) && archetype.Has(PreviousWorldTransform.Descriptor);
            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var entities = chunk.Entities;
                var worlds = chunk.GetColumn<WorldTransform>();
                var previous = interpolates ? chunk.GetColumn<PreviousWorldTransform>() : default;
                if (hasCamera)
                {
                    var columns = chunk.GetColumn<Camera>();
                    for (var i = 0; i < columns.Length; i++)
                    {
                        cameras.Add(new SpriteCameraInput(columns[i], worlds[i], entities[i].Value));
                    }
                }

                if (hasSprite)
                {
                    var columns = chunk.GetColumn<Sprite>();
                    for (var i = 0; i < columns.Length; i++)
                    {
                        var sprite = columns[i];
                        if (!assets.TryGet(sprite.Image, out var asset) || asset is null)
                        {
                            continue;
                        }

                        var matrix = interpolates && previous[i].HasValue ? TransformMath.Interpolate(previous[i], worlds[i], alpha) : worlds[i].Matrix;
                        sprites.Add(new SpriteCandidate(entities[i].Value, matrix, asset, sprite.Tint, sprite.SortLayer, sprite.RenderLayer, sprite.Flags, sprite.PixelsPerUnit));
                    }
                }

                if (hasMap)
                {
                    var columns = chunk.GetColumn<Tilemap>();
                    for (var i = 0; i < columns.Length; i++)
                    {
                        var map = columns[i];
                        if (!assets.TryGet(map.Map, out var asset) || asset is null)
                        {
                            continue;
                        }

                        var matrix = interpolates && previous[i].HasValue ? TransformMath.Interpolate(previous[i], worlds[i], alpha) : worlds[i].Matrix;
                        maps.Add(new TilemapCandidate(entities[i].Value, matrix, asset, map.Tint, map.SortLayer, map.RenderLayer, map.PixelsPerUnit));
                    }
                }
            }
        }
    }
}
