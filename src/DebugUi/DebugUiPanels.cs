#if DOTNETGE_DEBUGUI
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using DotNetGE.Ecs;

namespace DotNetGE.DebugUi;

/// <summary>The panels the engine ships: the Frame time graph and the World inspector (ADR 0012). The Entity browser is <see cref="EntityBrowser"/>.</summary>
internal static class DebugUiPanels
{
    /// <summary>The slowest Frame the Frame time graph's full height stands for at least: 30 frames per second.</summary>
    private const float GraphFloorMs = 33.3f;

    public static void FrameTime(DebugUiFrame frame)
    {
        var samples = frame.Service.FrameTimesMs;
        if (samples.Length == 0)
        {
            frame.Label("No frames yet");
            return;
        }

        var last = samples[^1];
        var sum = 0f;
        var max = 0f;
        foreach (var sample in samples)
        {
            sum += sample;
            max = Math.Max(max, sample);
        }

        frame.Label("Frame: " + Ms(last) + " ms");
        frame.Label("FPS: " + (last > 0f ? (1000f / last).ToString("F0", CultureInfo.InvariantCulture) : "0"));
        frame.Label("Avg: " + Ms(sum / samples.Length) + " ms");
        frame.Label("Max: " + Ms(max) + " ms");
        frame.Graph(samples, Math.Max(max, GraphFloorMs));
    }

    public static void World(DebugUiFrame frame)
    {
        var world = frame.World;
        frame.Label("Entities: " + world.EntityCount.ToString(CultureInfo.InvariantCulture));
        frame.Label("Archetypes: " + world.ArchetypeCount.ToString(CultureInfo.InvariantCulture));
        frame.Label("Texts: " + world.Text.Count.ToString(CultureInfo.InvariantCulture));
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (archetype.EntityCount == 0)
            {
                continue;
            }

            frame.Section("#" + archetype.Id.ToString(CultureInfo.InvariantCulture) + ": " + archetype.EntityCount.ToString(CultureInfo.InvariantCulture) + " entities in " + archetype.ChunkCount.ToString(CultureInfo.InvariantCulture) + " chunks");
            frame.Label(archetype.Types.Length == 0 ? "(no components)" : string.Join(", ", ComponentNames(archetype)));
        }
    }

    internal static string Ms(float value) => value.ToString("F1", CultureInfo.InvariantCulture);

    internal static string ShortName(string name)
    {
        var cut = Math.Max(name.LastIndexOf('.'), name.LastIndexOf('+'));
        return cut < 0 ? name : name[(cut + 1)..];
    }

    internal static string EntityName(Entity entity) =>
        "#" + entity.Index.ToString(CultureInfo.InvariantCulture) + " v" + entity.Generation.ToString(CultureInfo.InvariantCulture);

    private static string[] ComponentNames(Archetype archetype)
    {
        var names = new string[archetype.Types.Length];
        for (var i = 0; i < names.Length; i++)
        {
            names[i] = ShortName(archetype.Types[i].Name);
        }

        Array.Sort(names, StringComparer.Ordinal);
        return names;
    }
}

/// <summary>
/// The Entity browser panel (ADR 0012): the Entities of the World a page at a time, each a button that selects it, and under them the selected Entity's Components with every field's value, read from the
/// Entity's chunk by the field offsets the Component's descriptor lists.
/// </summary>
internal sealed class EntityBrowser
{
    private const int PageSize = 8;
    private const int MaxTextShown = 24;

    private int _page;

    public void Draw(DebugUiFrame frame)
    {
        var world = frame.World;
        var service = frame.Service;
        var total = world.EntityCount;
        var pages = Math.Max(1, (total + PageSize - 1) / PageSize);
        _page = Math.Clamp(_page, 0, pages - 1);
        frame.Label("Page " + (_page + 1).ToString(CultureInfo.InvariantCulture) + "/" + pages.ToString(CultureInfo.InvariantCulture) + ", " + total.ToString(CultureInfo.InvariantCulture) + " entities");
        if (frame.Button("prev", "< Previous") && _page > 0)
        {
            _page--;
        }

        if (frame.Button("next", "Next >") && _page < pages - 1)
        {
            _page++;
        }

        var skip = _page * PageSize;
        var shown = 0;
        for (var a = 0; a < world.ArchetypeCount && shown < PageSize; a++)
        {
            var archetype = world.GetArchetype(a);
            for (var c = 0; c < archetype.ChunkCount && shown < PageSize; c++)
            {
                var entities = archetype.GetChunk(c).Entities;
                for (var r = 0; r < entities.Length && shown < PageSize; r++)
                {
                    if (skip > 0)
                    {
                        skip--;
                        continue;
                    }

                    var entity = entities[r];
                    if (frame.Button("e" + entity.Value.ToString(CultureInfo.InvariantCulture), DebugUiPanels.EntityName(entity), highlighted: entity == service.SelectedEntity))
                    {
                        service.SelectedEntity = entity;
                    }

                    shown++;
                }
            }
        }

        var selected = service.SelectedEntity;
        if (!selected.IsNull && world.IsAlive(selected))
        {
            DrawSelected(frame, world, selected);
        }
    }

    private static void DrawSelected(DebugUiFrame frame, World world, Entity selected)
    {
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                var entities = chunk.Entities;
                for (var row = 0; row < entities.Length; row++)
                {
                    if (entities[row] != selected)
                    {
                        continue;
                    }

                    frame.Section("Selected " + DebugUiPanels.EntityName(selected));
                    var descriptors = archetype.Types.ToArray();
                    Array.Sort(descriptors, static (x, y) => string.CompareOrdinal(DebugUiPanels.ShortName(x.Name), DebugUiPanels.ShortName(y.Name)));
                    foreach (var descriptor in descriptors)
                    {
                        DrawComponent(frame, world, chunk, descriptor, row);
                    }

                    return;
                }
            }
        }
    }

    private static void DrawComponent(DebugUiFrame frame, World world, Chunk chunk, ComponentDescriptor descriptor, int row)
    {
        var name = DebugUiPanels.ShortName(descriptor.Name);
        if (descriptor.IsTag)
        {
            frame.Label(name + " (tag)");
            return;
        }

        frame.Section(name);
        var bytes = chunk.GetRowBytes(descriptor, row);
        var fields = descriptor.Fields;
        if (fields.Length == 0)
        {
            frame.Label(descriptor.Size.ToString(CultureInfo.InvariantCulture) + " bytes");
            return;
        }

        foreach (var field in fields)
        {
            frame.Label(field.Name + ": " + Format(world, field, bytes.Slice(field.Offset, field.Size)));
        }
    }

    private static string Format(World world, ComponentField field, ReadOnlySpan<byte> value)
    {
        var culture = CultureInfo.InvariantCulture;
        switch (field.Kind)
        {
            case ComponentFieldKind.Bool:
                return value[0] != 0 ? "true" : "false";
            case ComponentFieldKind.Int8:
                return ((sbyte)value[0]).ToString(culture);
            case ComponentFieldKind.UInt8:
                return value[0].ToString(culture);
            case ComponentFieldKind.Int16:
                return MemoryMarshal.Read<short>(value).ToString(culture);
            case ComponentFieldKind.UInt16:
                return MemoryMarshal.Read<ushort>(value).ToString(culture);
            case ComponentFieldKind.Int32:
                return MemoryMarshal.Read<int>(value).ToString(culture);
            case ComponentFieldKind.UInt32:
                return MemoryMarshal.Read<uint>(value).ToString(culture);
            case ComponentFieldKind.Int64:
                return MemoryMarshal.Read<long>(value).ToString(culture);
            case ComponentFieldKind.UInt64:
                return MemoryMarshal.Read<ulong>(value).ToString(culture);
            case ComponentFieldKind.Single:
                return MemoryMarshal.Read<float>(value).ToString("0.###", culture);
            case ComponentFieldKind.Double:
                return MemoryMarshal.Read<double>(value).ToString("0.###", culture);
            case ComponentFieldKind.Entity:
                var entity = new Entity(MemoryMarshal.Read<ulong>(value));
                return entity.IsNull ? "none" : DebugUiPanels.EntityName(entity);
            case ComponentFieldKind.AssetRef:
                return "asset 0x" + MemoryMarshal.Read<ulong>(value).ToString("X", culture);
            case ComponentFieldKind.TextHandle:
                var handle = new TextHandle(MemoryMarshal.Read<ulong>(value));
                if (handle.IsNone)
                {
                    return "none";
                }

                if (!world.Text.TryGet(handle, out var text))
                {
                    return "(missing)";
                }

                var shown = text.Text.Length > MaxTextShown ? text.Text[..MaxTextShown] + "..." : text.Text;
                return "\"" + shown + "\"";
            default:
                return "?";
        }
    }
}
#endif
