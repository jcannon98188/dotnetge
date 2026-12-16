using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Rhi;
using DotNetGE.Systems;
using DotNetGE.Transforms;

namespace DotNetGE.Renderer3D;

/// <summary>
/// The 3D Renderer as an ordinary Render System (ADR 0010). It reads the Cameras, mesh instances and lights of the World, blends the Transform of every Interpolated Entity between its last two
/// Fixed Updates by the Interpolation Alpha, and has the <see cref="MeshRenderer"/> draw them into the target. A Game registers the descriptors returned by <see cref="Create"/> next to the
/// Transform Systems.
/// </summary>
[UnstableApi]
public static class MeshSystems
{
    /// <summary>The name of the System <see cref="Create"/> returns.</summary>
    public const string DrawSystemName = "DotNetGE.Renderer3D.DrawMeshes";

    /// <summary>
    /// Makes the Render System. <paramref name="interpolationAlpha"/> gives the Interpolation Alpha of the frame (the Time Service's) and <paramref name="target"/> the texture to draw into, or
    /// <c>null</c> when there is none this frame (a minimized window), in which case nothing is drawn. The System is Exclusive: it records into the Device, which one System at a time may use.
    /// </summary>
    public static IReadOnlyList<SystemDescriptor> Create(MeshRenderer renderer, AssetService assets, Func<double> interpolationAlpha, Func<MeshRenderTarget?> target)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(target);
        return CreateSystems(renderer, assets, interpolationAlpha, target, () => renderer.Device.CreateCommandEncoder("meshes"), encoder => renderer.Device.Queue.Submit(encoder));
    }

    /// <summary>
    /// Makes the Render System over the Graphics Service (ADR 0008): it draws into the Service's backbuffer, or draws nothing in a Frame that has none (a minimised window), and records into a Command Encoder
    /// the Service hands out and submits, in System order, at the end of the Render Phase. The Renderer must have been made on the Service's Device, with the Service's <see cref="GraphicsService.BackbufferFormat"/>
    /// and, so the Renderers share their render targets, its <see cref="GraphicsService.TransientTextures"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The Renderer is on another Device than the Service, or draws into targets of another format than the Service's backbuffer.</exception>
    public static IReadOnlyList<SystemDescriptor> Create(MeshRenderer renderer, AssetService assets, Func<double> interpolationAlpha, GraphicsService graphics)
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
            () => graphics.HasBackbuffer ? new MeshRenderTarget(graphics.Backbuffer, graphics.BackbufferWidth, graphics.BackbufferHeight) : null,
            () => graphics.CreateCommandEncoder("meshes"),
            _ =>
            {
            });
    }

    private static IReadOnlyList<SystemDescriptor> CreateSystems(
        MeshRenderer renderer,
        AssetService assets,
        Func<double> interpolationAlpha,
        Func<MeshRenderTarget?> target,
        Func<CommandEncoder> beginEncoder,
        Action<CommandEncoder> submit)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(interpolationAlpha);
        var cameras = new List<MeshCameraInput>();
        var meshes = new List<MeshCandidate>();
        var lights = new List<MeshLight>();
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

                    Gather(world, assets, (float)interpolationAlpha(), cameras, meshes, lights);
                    if (cameras.Count == 0)
                    {
                        return;
                    }

                    var encoder = beginEncoder();
                    renderer.Record(encoder, texture, CollectionsMarshal.AsSpan(cameras), CollectionsMarshal.AsSpan(meshes), CollectionsMarshal.AsSpan(lights));
                    encoder.Finish();
                    submit(encoder);
                },
                reads: [Camera.Descriptor, MeshInstance.Descriptor, SkinnedMesh.Descriptor, MorphWeights.Descriptor, DirectionalLight.Descriptor, PointLight.Descriptor, AmbientLight.Descriptor, WorldTransform.Descriptor, PreviousWorldTransform.Descriptor, Interpolated.Descriptor],
                isExclusive: true),
        ];
    }

    /// <summary>
    /// Reads the cameras, the loaded mesh instances and the lights out of <paramref name="world"/>. An Entity needs a <see cref="WorldTransform"/> to count. A mesh instance whose mesh, or whose
    /// material override, is not loaded is left out. The Transform of an Entity tagged <see cref="Interpolated"/> whose previous Transform is set is the blend of the two by
    /// <paramref name="alpha"/>; every other Entity is where it is. A directional light shines along its Entity's -Z, a point light shines from the Entity's position.
    /// </summary>
    public static void Gather(World world, AssetService assets, float alpha, List<MeshCameraInput> cameras, List<MeshCandidate> meshes, List<MeshLight> lights)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(cameras);
        ArgumentNullException.ThrowIfNull(meshes);
        ArgumentNullException.ThrowIfNull(lights);
        cameras.Clear();
        meshes.Clear();
        lights.Clear();
        var palettes = SkinPalettes.Of(world);
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(WorldTransform.Descriptor))
            {
                continue;
            }

            var hasCamera = archetype.Has(Camera.Descriptor);
            var hasMesh = archetype.Has(MeshInstance.Descriptor);
            var hasSkin = hasMesh && archetype.Has(SkinnedMesh.Descriptor);
            var hasMorph = hasSkin && archetype.Has(MorphWeights.Descriptor);
            var hasDirectional = archetype.Has(DirectionalLight.Descriptor);
            var hasPoint = archetype.Has(PointLight.Descriptor);
            var hasAmbient = archetype.Has(AmbientLight.Descriptor);
            if (!hasCamera && !hasMesh && !hasDirectional && !hasPoint && !hasAmbient)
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
                        cameras.Add(new MeshCameraInput(columns[i], worlds[i], entities[i].Value));
                    }
                }

                if (hasMesh)
                {
                    var columns = chunk.GetColumn<MeshInstance>();
                    var skins = hasSkin ? chunk.GetColumn<SkinnedMesh>() : default;
                    var morphs = hasMorph ? chunk.GetColumn<MorphWeights>() : default;
                    for (var i = 0; i < columns.Length; i++)
                    {
                        var instance = columns[i];
                        if (!assets.TryGet(instance.Mesh, out var mesh) || mesh is null)
                        {
                            continue;
                        }

                        MaterialAsset? material = null;
                        if (!instance.MaterialOverride.IsNull && (!assets.TryGet(instance.MaterialOverride, out material) || material is null))
                        {
                            continue;
                        }

                        MeshDeformation? deformation = null;
                        if (hasSkin && !skins[i].Skin.IsNull)
                        {
                            // A mesh whose skin is not loaded yet is not drawn, like one whose mesh is not.
                            if (!assets.TryGet(skins[i].Skin, out var skin) || skin is null)
                            {
                                continue;
                            }

                            deformation = Deform(skin, skins[i].Skeleton, hasMorph ? morphs[i] : null, palettes);
                        }

                        var matrix = Placed(interpolates, previous, worlds, i, alpha);
                        meshes.Add(new MeshCandidate(entities[i].Value, matrix, mesh, material, instance.RenderLayer, instance.Flags, deformation));
                    }
                }

                if (hasDirectional)
                {
                    var columns = chunk.GetColumn<DirectionalLight>();
                    for (var i = 0; i < columns.Length; i++)
                    {
                        var matrix = Placed(interpolates, previous, worlds, i, alpha);
                        var direction = Vector3.Normalize(Vector3.TransformNormal(-Vector3.UnitZ, matrix));
                        lights.Add(new MeshLight(MeshLightKind.Directional, Vector3.Zero, direction, columns[i].Color * columns[i].Intensity, 0, columns[i].CastsShadows));
                    }
                }

                if (hasPoint)
                {
                    var columns = chunk.GetColumn<PointLight>();
                    for (var i = 0; i < columns.Length; i++)
                    {
                        var matrix = Placed(interpolates, previous, worlds, i, alpha);
                        lights.Add(new MeshLight(MeshLightKind.Point, matrix.Translation, Vector3.Zero, columns[i].Color * columns[i].Intensity, columns[i].Range, false));
                    }
                }

                if (hasAmbient)
                {
                    var columns = chunk.GetColumn<AmbientLight>();
                    for (var i = 0; i < columns.Length; i++)
                    {
                        lights.Add(new MeshLight(MeshLightKind.Ambient, Vector3.Zero, Vector3.Zero, columns[i].Color * columns[i].Intensity, 0, false));
                    }
                }
            }
        }
    }

    /// <summary>
    /// What deforms a skinned mesh this frame: the skeleton's palette when it has one, and the morph weights the mesh Entity's own <see cref="MorphWeights"/> gives, else the palette's, else none (every weight 0).
    /// </summary>
    private static MeshDeformation Deform(SkinAsset skin, Entity skeleton, MorphWeights? own, SkinPalettes palettes)
    {
        var found = palettes.TryGet(skeleton, out var palette);
        var morph = own ?? default;
        if (own is null && found)
        {
            for (var i = 0; i < Math.Min(palette.Morph.Length, MorphWeights.Capacity); i++)
            {
                morph[i] = palette.Morph[i];
            }
        }

        return new MeshDeformation(skin, found ? palette.Joints : null, morph);
    }

    private static Matrix4x4 Placed(bool interpolates, ReadOnlySpan<PreviousWorldTransform> previous, ReadOnlySpan<WorldTransform> worlds, int index, float alpha) =>
        interpolates && previous[index].HasValue ? TransformMath.Interpolate(previous[index], worlds[index], alpha) : worlds[index].Matrix;
}
