using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Rhi;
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
        ArgumentNullException.ThrowIfNull(target);
        return CreateSystems(renderer, assets, interpolationAlpha, target, () => renderer.Device.CreateCommandEncoder("sprites"), encoder => renderer.Device.Queue.Submit(encoder));
    }

    /// <summary>
    /// Makes the Render System over the Graphics Service (ADR 0008): it draws into the Service's backbuffer, or draws nothing in a Frame that has none (a minimised window), and records into a Command Encoder
    /// the Service hands out and submits, in System order, at the end of the Render Phase. The Renderer must have been made on the Service's Device, with the Service's <see cref="GraphicsService.BackbufferFormat"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The Renderer is on another Device than the Service, or draws into targets of another format than the Service's backbuffer.</exception>
    public static IReadOnlyList<SystemDescriptor> Create(SpriteRenderer renderer, AssetService assets, Func<double> interpolationAlpha, GraphicsService graphics)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(graphics);
        if (renderer.Device != graphics.Device)
        {
            throw new ArgumentException("The Renderer draws on another Device than the Graphics Service.", nameof(renderer));
        }

        if (renderer.TargetFormat != graphics.BackbufferFormat)
        {
            throw new ArgumentException($"The Renderer draws into {renderer.TargetFormat} targets and the Graphics Service's backbuffer is {graphics.BackbufferFormat}.", nameof(renderer));
        }

        return CreateSystems(
            renderer,
            assets,
            interpolationAlpha,
            () => graphics.HasBackbuffer ? new SpriteRenderTarget(graphics.Backbuffer, graphics.BackbufferWidth, graphics.BackbufferHeight) : null,
            () => graphics.CreateCommandEncoder("sprites"),
            _ =>
            {
            });
    }

    private static IReadOnlyList<SystemDescriptor> CreateSystems(
        SpriteRenderer renderer,
        AssetService assets,
        Func<double> interpolationAlpha,
        Func<SpriteRenderTarget?> target,
        Func<CommandEncoder> beginEncoder,
        Action<CommandEncoder> submit)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(interpolationAlpha);
        var cameras = new List<SpriteCameraInput>();
        var sprites = new List<SpriteCandidate>();
        var maps = new List<TilemapCandidate>();
        var lighting = new SpriteLighting();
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

                    var alpha = (float)interpolationAlpha();
                    Gather(world, assets, alpha, cameras, sprites, maps);
                    if (cameras.Count == 0)
                    {
                        return;
                    }

                    var lit = renderer.CanLight && GatherLighting(world, alpha, maps, lighting);

                    var encoder = beginEncoder();
                    renderer.Record(
                        encoder,
                        texture,
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(cameras),
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(sprites),
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(maps),
                        lit ? lighting : null);
                    encoder.Finish();
                    submit(encoder);
                },
                reads: [Camera.Descriptor, Sprite.Descriptor, Tilemap.Descriptor, Light2D.Descriptor, ShadowCaster2D.Descriptor, AmbientLight2D.Descriptor, WorldTransform.Descriptor, PreviousWorldTransform.Descriptor, Interpolated.Descriptor],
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

    /// <summary>
    /// Fills <paramref name="lighting"/> from <paramref name="world"/>: the ambient colour (the sum of every <see cref="AmbientLight2D"/>), a light for every <see cref="Light2D"/> that has a
    /// <see cref="WorldTransform"/>, and a hull for every <see cref="ShadowCaster2D"/> with one, and for every occluder of the tilemaps in <paramref name="maps"/> (the ones <see cref="Gather(World, AssetService, float, List{SpriteCameraInput}, List{SpriteCandidate}, List{TilemapCandidate})"/> made).
    /// Returns whether the World has a light or an ambient light at all; if it has none, the frame is drawn unlit.
    /// </summary>
    public static bool GatherLighting(World world, float alpha, IReadOnlyList<TilemapCandidate> maps, SpriteLighting lighting)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(lighting);
        lighting.Clear();
        var any = false;
        var corners = new Vector2[4];
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            var hasAmbient = archetype.Has(AmbientLight2D.Descriptor);
            var placed = archetype.Has(WorldTransform.Descriptor);
            var hasLight = placed && archetype.Has(Light2D.Descriptor);
            var hasCaster = placed && archetype.Has(ShadowCaster2D.Descriptor);
            if (!hasAmbient && !hasLight && !hasCaster)
            {
                continue;
            }

            var interpolates = placed && archetype.Has(Interpolated.Descriptor) && archetype.Has(PreviousWorldTransform.Descriptor);
            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var entities = chunk.Entities;
                var worlds = placed ? chunk.GetColumn<WorldTransform>() : default;
                var previous = interpolates ? chunk.GetColumn<PreviousWorldTransform>() : default;
                if (hasAmbient)
                {
                    var columns = chunk.GetColumn<AmbientLight2D>();
                    for (var i = 0; i < columns.Length; i++)
                    {
                        lighting.Ambient += columns[i].Color;
                        any = true;
                    }
                }

                if (hasLight)
                {
                    var columns = chunk.GetColumn<Light2D>();
                    for (var i = 0; i < columns.Length; i++)
                    {
                        var light = columns[i];
                        var matrix = interpolates && previous[i].HasValue ? TransformMath.Interpolate(previous[i], worlds[i], alpha) : worlds[i].Matrix;
                        lighting.Lights.Add(new LightCandidate(
                            entities[i].Value, new Vector2(matrix.M41, matrix.M42), new Vector2(matrix.M11, matrix.M12), light.Color, light.Intensity, light.Radius, light.InnerAngle, light.OuterAngle, light.Kind,
                            light.CastsShadows));
                        any = true;
                    }
                }

                if (hasCaster)
                {
                    var columns = chunk.GetColumn<ShadowCaster2D>();
                    for (var i = 0; i < columns.Length; i++)
                    {
                        var half = columns[i].HalfSize;
                        var matrix = interpolates && previous[i].HasValue ? TransformMath.Interpolate(previous[i], worlds[i], alpha) : worlds[i].Matrix;
                        corners[0] = Vector2.Transform(new Vector2(-half.X, -half.Y), matrix);
                        corners[1] = Vector2.Transform(new Vector2(half.X, -half.Y), matrix);
                        corners[2] = Vector2.Transform(new Vector2(half.X, half.Y), matrix);
                        corners[3] = Vector2.Transform(new Vector2(-half.X, half.Y), matrix);
                        if (LightHullBuilder.Build(corners, out var hull) == LightHullStatus.Built && hull is not null)
                        {
                            lighting.Hulls.Add(hull);
                        }
                    }
                }
            }
        }

        foreach (var map in maps)
        {
            var perUnit = map.PixelsPerUnit > 0 ? map.PixelsPerUnit : Sprite.DefaultPixelsPerUnit;
            foreach (var occluder in map.Map.Occluders)
            {
                var points = new Vector2[occluder.Count];
                for (var p = 0; p < points.Length; p++)
                {
                    // Map pixels run down from the map's top-left corner; the world runs up from the Entity's origin.
                    var world3 = Vector3.Transform(new Vector3(occluder[p].X / perUnit, -occluder[p].Y / perUnit, 0), map.World);
                    points[p] = new Vector2(world3.X, world3.Y);
                }

                if (LightHullBuilder.Build(points, out var hull) == LightHullStatus.Built && hull is not null)
                {
                    lighting.Hulls.Add(hull);
                }
            }
        }

        return any;
    }
}
