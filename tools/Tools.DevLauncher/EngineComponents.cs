using System;
using System.Collections.Generic;
using System.Reflection;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Gui;
using DotNetGE.Gui.Renderer;
using DotNetGE.Particles;
using DotNetGE.Renderer2D;
using DotNetGE.Renderer3D;
using DotNetGE.Transforms;

namespace DotNetGE.Tools.DevLauncher;

/// <summary>
/// The Components the engine's Systems and Renderers put in a Game's World (Transforms, Sprites, Meshes, Emitters, GUI nodes): a Game Module's generated registry describes only its own, so the launcher hands the rest to
/// <see cref="DevHost"/> as host Components, and a Reload carries them through the Snapshot (ADR 0004).
/// </summary>
internal static class EngineComponents
{
    /// <summary>The descriptors of every engine Component a Game of the launcher can have in its World.</summary>
    public static IReadOnlyList<ComponentDescriptor> All { get; } = Collect();

    private static List<ComponentDescriptor> Collect()
    {
        var all = new List<ComponentDescriptor>
        {
            LocalTransform.Descriptor,
            WorldTransform.Descriptor,
            PreviousWorldTransform.Descriptor,
            Interpolated.Descriptor,
        };
        var seen = new HashSet<ulong>();
        foreach (var descriptor in all)
        {
            seen.Add(descriptor.StableId);
        }

        // The generator wrote one registry per engine assembly that declares [Component] structs.
        Assembly[] assemblies =
        [
            typeof(Sprite).Assembly,
            typeof(GuiService).Assembly,
            typeof(SpriteRenderer).Assembly,
            typeof(MeshRenderer).Assembly,
            typeof(GuiRenderer).Assembly,
            typeof(ParticleRenderer).Assembly,
        ];
        foreach (var assembly in assemblies)
        {
            var registry = assembly.GetType(assembly.GetName().Name + ".GeneratedComponents");
            if (registry?.GetProperty("All", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not IReadOnlyList<ComponentDescriptor> descriptors)
            {
                continue;
            }

            foreach (var descriptor in descriptors)
            {
                if (seen.Add(descriptor.StableId))
                {
                    all.Add(descriptor);
                }
            }
        }

        return all;
    }
}
