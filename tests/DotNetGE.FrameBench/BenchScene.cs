using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.FrameBench;

/// <summary>One built scene at one entity count: <see cref="Frame"/> does the work of one frame, and is what is timed.</summary>
public interface IFrameScene : IDisposable
{
    /// <summary>The entity count the scene was built for: Entities, sprites, mesh instances, Particles or bodies, whichever the scene is made of.</summary>
    int Count { get; }

    /// <summary>What the last <see cref="Frame"/> handed to the renderer or the simulation, as a count: sprites drawn, mesh instances drawn, draws of Particles, or bodies stepped. Zero before the first frame.</summary>
    int Processed { get; }

    /// <summary>Does the work of one frame. After the first few frames it must not allocate.</summary>
    void Frame();

    /// <summary>A hash of the scene's state, which is the same for the same count and the same number of frames on every run: scenes are deterministic (fixed seeds, no wall clock).</summary>
    ulong StateHash();
}

/// <summary>A scene the harness can build at several entity counts. <see cref="NeedsGpu"/> scenes draw through a Backend and are built with a <see cref="GpuContext"/>.</summary>
/// <param name="Name">The scene's name in results and on the command line.</param>
/// <param name="Description">What one frame does.</param>
/// <param name="NeedsGpu">True when the scene draws on a Device.</param>
/// <param name="Counts">The three entity counts the harness measures, smallest first.</param>
/// <param name="Create">Builds the scene for a count; the context is null for a scene that does not need a GPU.</param>
public sealed record BenchScene(string Name, string Description, bool NeedsGpu, IReadOnlyList<int> Counts, Func<GpuContext?, int, IFrameScene> Create)
{
    /// <summary>Builds the scene at <paramref name="count"/>.</summary>
    public IFrameScene Build(GpuContext? gpu, int count)
    {
        if (NeedsGpu && gpu is null)
        {
            throw new InvalidOperationException($"The scene {Name} draws on a GPU and needs a GpuContext.");
        }

        return Create(gpu, count);
    }
}

/// <summary>The scenes of the harness, one for each layer the showcase demos stress. A demo reuses a scene by building it at its own count.</summary>
public static class BenchScenes
{
    /// <summary>The scene names every full run must report, in the order of <see cref="All"/>.</summary>
    public static IReadOnlyList<string> Names => All.Select(s => s.Name).ToArray();

    /// <summary>Every scene.</summary>
    public static IReadOnlyList<BenchScene> All { get; } =
    [
        new("ecs", "Entities with a position, velocity and age: two Systems each frame, one of which retires one in a hundred Entities and spawns a replacement through a Command Buffer.", false, [10_000, 100_000, 400_000], (_, count) => new EcsScene(count)),
        new("physics2d", "Dynamic boxes and circles piled in a walled arena, one fixed step through the ECS layer on the serial executor, sleeping off so every body stays in the work.", false, [250, 1_000, 4_000], (_, count) => new Physics2DScene(count)),
        new("sprites", "Sprites moving across a 16 by 9 view, four sort layers, drawn by the SpriteRenderer into a 1280 by 720 target through the Graphics Service.", true, [2_000, 10_000, 50_000], (gpu, count) => new SpriteScene(gpu!, count)),
        new("particles", "One looping Emitter holding its pool full, simulated by the GPU kernel and drawn instanced, into a 1280 by 720 target.", true, [4_096, 16_384, 65_536], (gpu, count) => new ParticleScene(gpu!, count)),
        new("meshes", "Lit PBR boxes in a grid seen by a perspective camera, one directional light, drawn by the MeshRenderer into a 1280 by 720 target.", true, [500, 2_000, 8_000], (gpu, count) => new MeshScene(gpu!, count)),
    ];

    /// <summary>The scene called <paramref name="name"/>, or null.</summary>
    public static BenchScene? Find(string name) => All.FirstOrDefault(s => s.Name == name);
}

/// <summary>A fixed pseudo-random sequence (SplitMix64), so a scene is the same on every machine and every run, whatever the runtime's own generator does.</summary>
public struct BenchRandom
{
    private ulong _state;

    /// <summary>Starts the sequence at <paramref name="seed"/>.</summary>
    public BenchRandom(ulong seed) => _state = seed;

    /// <summary>The next 64 bits.</summary>
    public ulong NextUInt64()
    {
        _state += 0x9E3779B97F4A7C15UL;
        var z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>The next float in [0, 1).</summary>
    public float NextSingle() => (NextUInt64() >> 40) / (float)(1UL << 24);

    /// <summary>The next float in [<paramref name="min"/>, <paramref name="max"/>).</summary>
    public float NextSingle(float min, float max) => min + ((max - min) * NextSingle());

    /// <summary>The next integer in [0, <paramref name="bound"/>).</summary>
    public int NextInt(int bound) => (int)(NextUInt64() % (ulong)bound);
}
