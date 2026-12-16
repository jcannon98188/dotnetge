using System;
using System.Numerics;
using DotNetGE.Graphics;
using DotNetGE.Particles;
using DotNetGE.Particles.Cases;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Images.Cases;

/// <summary>The capability tag of the Particle Cases that read the GPU pool back (ADR 0014, ADR 0020).</summary>
public static class ParticleImageCapabilities
{
    /// <summary>The test-only readback hook is compiled into the Particles package, which it is in every configuration but Release.</summary>
    public const string Readback = "images.particles";

    /// <summary>True when this build of the Cases has the hook to read the pool with; the host advertises <see cref="Readback"/> when it does.</summary>
    public static bool HookCompiledIn =>
#if DOTNETGE_PARTICLE_READBACK
        true;
#else
        false;
#endif
}

/// <summary>
/// The Particle kernel and draw shader on real GPUs (ADR 0014, ADR 0020). The kernel is compiled by our own Shader Compiler to SPIR-V and DXIL and run through the RHI on the Vulkan and Direct3D 12 Backends; the test-only
/// readback hook brings the pool back and every slot is compared with the reference simulator: the number of Particles alive exactly, the floats within the named tolerance <c>particle-slot-float</c>. The draw shader is
/// held to texels worked out from the geometry. The Cases exist in every configuration, so the Case count is constant; in a Release build the hook is not there and the host does not run them.
/// </summary>
public static class ParticleCases
{
    private const int Blocks = 16;

    [Case(ImageCapabilities.Vulkan, ParticleImageCapabilities.Readback)]
    public static void Vulkan_a_burst_under_gravity_matches_the_reference_slot_by_slot() => Run(ImageBackendKind.Vulkan, BurstUnderGravity);

    [Case(ImageCapabilities.D3D12, ParticleImageCapabilities.Readback)]
    public static void D3D12_a_burst_under_gravity_matches_the_reference_slot_by_slot() => Run(ImageBackendKind.D3D12, BurstUnderGravity);

    [Case(ImageCapabilities.Vulkan, ParticleImageCapabilities.Readback)]
    public static void Vulkan_random_Definitions_match_the_reference_slot_by_slot() => Run(ImageBackendKind.Vulkan, RandomDefinitions);

    [Case(ImageCapabilities.D3D12, ParticleImageCapabilities.Readback)]
    public static void D3D12_random_Definitions_match_the_reference_slot_by_slot() => Run(ImageBackendKind.D3D12, RandomDefinitions);

    [Case(ImageCapabilities.Vulkan, ParticleImageCapabilities.Readback)]
    public static void Vulkan_a_Particle_is_drawn_while_it_lives_and_not_after() => Run(ImageBackendKind.Vulkan, LivingAndDead);

    [Case(ImageCapabilities.D3D12, ParticleImageCapabilities.Readback)]
    public static void D3D12_a_Particle_is_drawn_while_it_lives_and_not_after() => Run(ImageBackendKind.D3D12, LivingAndDead);

    [Case(ImageCapabilities.Vulkan, ParticleImageCapabilities.Readback)]
    public static void Vulkan_alpha_premultiplied_and_additive_blending_give_the_texels_worked_out_by_hand() => Run(ImageBackendKind.Vulkan, BlendModes);

    // There is no Direct3D 12 variant of the blending Case: the D3D12 Backend does not translate a pipeline's blend state yet (it writes One/Zero for every target), so any blended draw on it comes out
    // unblended, for the sprite renderer as much as for Particles. Add the variant when that Backend gains blending.

#if DOTNETGE_PARTICLE_READBACK
    private static void Run(ImageBackendKind kind, Action<ParticleRig> scenario)
    {
        using var context = ImageContext.Open(kind);
        using var rig = new ParticleRig(context);
        scenario(rig);
        var diagnostics = context.Device.TakeDiagnostics();
        Assert.True(diagnostics.Count == 0, "the Device reported: " + string.Join(" | ", diagnostics));
    }

    /// <summary>
    /// 200 Particles burst from a box at once into a ring of 192 slots, so the ring wraps and the oldest eight are overwritten, and fall under gravity with drag and a bouncing floor for 40 Frames of 1/32 s.
    /// The pool is compared with the reference after the burst and after each tenth Frame.
    /// </summary>
    private static void BurstUnderGravity(ParticleRig rig)
    {
        var definition = new EmitterDefinition
        {
            Name = "burst",
            Duration = 0.5f,
            Bursts = [new ParticleBurst(0, 200)],
            MaxParticles = 192,
            Lifetime = new ParticleRange(0.5f, 2f),
            Speed = new ParticleRange(0.5f, 2f),
            Size = new ParticleRange(0.05f, 0.2f),
            Rotation = new ParticleRange(0, 3),
            AngularVelocity = new ParticleRange(-2, 2),
            StartColorA = new Vector4(1, 0, 0, 1),
            StartColorB = new Vector4(0, 0, 1, 0.5f),
            Shape = EmitterShape.Box,
            ShapeSize = new Vector3(1, 0.5f, 0.25f),
            Space = ParticleSpace.Local,
            Acceleration = new Vector3(0, -4, 0),
            Drag = 0.3f,
            Planes = [new ParticlePlane(new Vector3(0, 1, 0), -1.5f)],
            Restitution = 0.6f,
        };
        var frames = new int[41];
        Array.Fill(frames, 2);
        frames[0] = 0;
        var play = new Playback(rig, definition, 12345, Matrix4x4.Identity);
        for (var i = 0; i < frames.Length; i++)
        {
            play.Frame(frames[i]);
            if (i == 0 || i % 10 == 0)
            {
                play.Compare($"after Frame {i + 1}");
            }
        }
    }

    /// <summary>Eight Definitions drawn at random (every shape, both spaces, forces, colliders, rings that wrap) are played for 60 Frames of 1 to 4 sixty-fourths of a second and compared with the reference.</summary>
    private static void RandomDefinitions(ParticleRig rig)
    {
        var random = new SeededRandom(CaseSeed.Use());
        for (var trial = 0; trial < 8; trial++)
        {
            var definition = RandomDefinition(ref random, trial);
            var world = Matrix4x4.CreateFromYawPitchRoll((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble()) * Matrix4x4.CreateTranslation(1, 2, 3);
            var play = new Playback(rig, definition, (uint)random.NextInt(1 << 30), world);
            for (var frame = 0; frame < 60; frame++)
            {
                play.Frame(frame == 0 ? 0 : 1 + random.NextInt(4));
            }

            play.Compare($"trial {trial} ({definition.Shape}, {definition.Space}, capacity {definition.Capacity})");
            play.Release();
        }
    }

    private static EmitterDefinition RandomDefinition(ref SeededRandom random, int trial)
    {
        float Between(ref SeededRandom r, double low, double high) => (float)(low + (r.NextDouble() * (high - low)));
        var lifeMin = Between(ref random, 0.2, 1.0);
        var speedMin = Between(ref random, 0, 2);
        var sizeMin = Between(ref random, 0.05, 0.2);
        var spinMin = Between(ref random, -2, 0);
        var normal = Vector3.Normalize(new Vector3(Between(ref random, -0.3, 0.3), 1, Between(ref random, -0.3, 0.3)));
        var colliding = random.NextInt(2) == 0;
        return new EmitterDefinition
        {
            Name = "random " + trial,
            Duration = 0.5f + (random.NextInt(4) * 0.25f),
            Looping = random.NextInt(2) == 0,
            Rate = 20 + random.NextInt(220),
            Bursts = random.NextInt(2) == 0 ? [new ParticleBurst(0.25f, 10 + random.NextInt(60))] : [],
            MaxParticles = (64 * (1 + random.NextInt(3))) - random.NextInt(20),
            Lifetime = new ParticleRange(lifeMin, lifeMin + Between(ref random, 0.05, 1.0)),
            Speed = new ParticleRange(speedMin, speedMin + Between(ref random, 0, 2)),
            Size = new ParticleRange(sizeMin, sizeMin + Between(ref random, 0, 0.2)),
            Rotation = new ParticleRange(0, Between(ref random, 0, 6)),
            AngularVelocity = new ParticleRange(spinMin, spinMin + Between(ref random, 0, 3)),
            StartColorA = new Vector4(Between(ref random, 0, 1), Between(ref random, 0, 1), Between(ref random, 0, 1), 1),
            StartColorB = new Vector4(Between(ref random, 0, 1), Between(ref random, 0, 1), Between(ref random, 0, 1), Between(ref random, 0, 1)),
            Shape = (EmitterShape)random.NextInt(7),
            ShapeSize = new Vector3(Between(ref random, 0.1, 2), Between(ref random, 0.1, 1.4), Between(ref random, 0.1, 2)),
            Space = random.NextInt(2) == 0 ? ParticleSpace.Local : ParticleSpace.World,
            Acceleration = new Vector3(Between(ref random, -3, 3), Between(ref random, -5, 1), Between(ref random, -3, 3)),
            Drag = random.NextInt(2) == 0 ? 0 : Between(ref random, 0, 1),
            TurbulenceStrength = random.NextInt(2) == 0 ? 0 : Between(ref random, 0, 3),
            TurbulenceFrequency = Between(ref random, 0.5, 3),
            TurbulenceScroll = Between(ref random, 0, 2),
            Planes = colliding ? [new ParticlePlane(normal, Between(ref random, -1.5, 0.5))] : [],
            Restitution = Between(ref random, 0, 1),
        };
    }

    /// <summary>
    /// One Particle at the origin, size 2, red, for one second, on an orthographic camera 8 units tall over 64 pixels: its quad covers pixels 24 to 40 in both directions. While it lives (in the Frame it is born
    /// and after half a second) the texel at (32, 32) is red and the corner is black; once its second is up it is not drawn at all.
    /// </summary>
    private static void LivingAndDead(ParticleRig rig)
    {
        var definition = new EmitterDefinition
        {
            Name = "probe",
            Duration = 1,
            Bursts = [new ParticleBurst(0, 1)],
            MaxParticles = 1,
            Lifetime = ParticleRange.Of(1),
            Speed = ParticleRange.Of(0),
            Size = ParticleRange.Of(2),
            StartColorA = new Vector4(1, 0, 0, 1),
            StartColorB = new Vector4(1, 0, 0, 1),
            Space = ParticleSpace.Local,
        };
        var play = new Playback(rig, definition, 1, Matrix4x4.Identity);
        var red = new Rgba(255, 0, 0, 255);
        var black = new Rgba(0, 0, 0, 255);
        play.Frame(0, draw: true, clearTo: new Color(0, 0, 0, 1));
        var pixels = rig.Pixels();
        AssertTexel(pixels, 32, 32, red, 0, "the center of the Particle in the Frame it is born");
        AssertTexel(pixels, 24, 24, red, 0, "the top-left texel of its quad");
        AssertTexel(pixels, 39, 39, red, 0, "the bottom-right texel of its quad");
        AssertTexel(pixels, 23, 32, black, 0, "just left of its quad");
        AssertTexel(pixels, 40, 32, black, 0, "just right of its quad");
        AssertTexel(pixels, 2, 2, black, 0, "the corner");

        play.Frame(32, draw: true, clearTo: new Color(0, 0, 0, 1));
        AssertTexel(rig.Pixels(), 32, 32, red, 0, "half a second on, at rest");

        play.Frame(32, draw: true, clearTo: new Color(0, 0, 0, 1));
        pixels = rig.Pixels();
        AssertTexel(pixels, 32, 32, black, 0, "a second on, the Particle has lived its life and is not drawn");
        play.Compare("a dead Particle stays dead");
    }

    /// <summary>
    /// Three Emitters side by side over a blue target, each with one Particle of size 1 (8 pixels) and color (1, 0, 0) at half alpha: straight alpha gives 0.5 red + 0.5 blue, premultiplied (the shader scales
    /// the color by its alpha) gives the same, additive gives 0.5 red + blue.
    /// </summary>
    private static void BlendModes(ParticleRig rig)
    {
        var plays = new Playback[3];
        var blends = new[] { ParticleBlend.Alpha, ParticleBlend.Premultiplied, ParticleBlend.Additive };
        var offsets = new[] { -2f, 0f, 2f };
        for (var i = 0; i < 3; i++)
        {
            var definition = new EmitterDefinition
            {
                Name = "blend " + blends[i],
                Duration = 1,
                Bursts = [new ParticleBurst(0, 1)],
                MaxParticles = 1,
                Lifetime = ParticleRange.Of(1),
                Speed = ParticleRange.Of(0),
                Size = ParticleRange.Of(1),
                StartColorA = new Vector4(1, 0, 0, 0.5f),
                StartColorB = new Vector4(1, 0, 0, 0.5f),
                Space = ParticleSpace.World,
                Blend = blends[i],
            };
            plays[i] = new Playback(rig, definition, 1, Matrix4x4.CreateTranslation(offsets[i], 0, 0));
        }

        rig.Frame([.. Array.ConvertAll(plays, p => p.Next(0))], draw: true, clearTo: new Color(0, 0, 1, 1));
        var pixels = rig.Pixels();
        AssertTexel(pixels, 16, 32, new Rgba(128, 0, 128, 255), 2, "straight alpha, left");
        AssertTexel(pixels, 32, 32, new Rgba(128, 0, 128, 255), 2, "premultiplied, middle");
        AssertTexel(pixels, 48, 32, new Rgba(128, 0, 255, 255), 2, "additive, right");
        AssertTexel(pixels, 24, 32, new Rgba(0, 0, 255, 255), 0, "between the quads");
    }

    private static void AssertTexel(byte[] pixels, int x, int y, Rgba expected, int tolerance, string what)
    {
        var at = ((y * ParticleRig.Size) + x) * 4;
        var actual = new Rgba(pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]);
        Assert.True(
            Math.Abs(actual.R - expected.R) <= tolerance && Math.Abs(actual.G - expected.G) <= tolerance && Math.Abs(actual.B - expected.B) <= tolerance,
            $"particles at ({x}, {y}), {what}: the texel is {actual} but should be {expected} within {tolerance} per channel");
    }

    /// <summary>One Emitter played through the real playback and the real renderer, with a reference simulator fed the same spawns.</summary>
    private sealed class Playback
    {
        private readonly ParticleRig _rig;
        private readonly EmitterDefinition _definition;
        private readonly uint _seed;
        private readonly Matrix4x4 _world;
        private readonly ReferenceSimulator _reference;
        private readonly int _first;
        private Emitter _emitter;
        private long _frame;

        public Playback(ParticleRig rig, EmitterDefinition definition, uint seed, Matrix4x4 world)
        {
            _rig = rig;
            _definition = definition;
            _seed = seed;
            _world = world;
            _reference = new ReferenceSimulator(definition, seed, world);
            Assert.True(rig.Renderer.Pool.TryAllocate(definition.Blocks, out _first), "the pool has room for the Emitter");
            _emitter = Emitter.Create(new EmitterHandle(1), seed);
            _emitter.FirstBlock = _first;
        }

        /// <summary>Advances the Emitter by <paramref name="units"/> sixty-fourths of a second and returns what the renderer is told about it; the reference is fed the same.</summary>
        public ParticleEmitterFrame Next(int units)
        {
            _frame++;
            var dt = units / 64.0;
            EmitterPlayback.Advance(_definition, ref _emitter, dt, _frame);
            var clear = _frame == 1;
            _reference.Step(dt, _emitter.Time, _emitter.SpawnStart, _emitter.SpawnCount, clear);
            return new ParticleEmitterFrame(_definition, _seed, _first, _emitter.SpawnStart, _emitter.SpawnCount, (float)dt, _emitter.Time, clear, _world);
        }

        public void Frame(int units, bool draw = false, Color clearTo = default)
        {
            _rig.Frame([Next(units)], draw, clearTo);
        }

        public void Release() => _rig.Renderer.Pool.Free(_first);

        /// <summary>Reads the pool back and compares every slot of the Emitter's slice with the reference.</summary>
        public void Compare(string when)
        {
            var slots = _rig.Read(_first * EmitterDefinition.BlockSize, _definition.Capacity);
            var expected = _reference.Slots;
            var tolerance = Tolerances.Of("particle-slot-float");
            var aliveGpu = 0;
            var aliveReference = 0;
            for (var i = 0; i < slots.Length; i++)
            {
                aliveGpu += slots[i].Alive ? 1 : 0;
                aliveReference += expected[i].Alive ? 1 : 0;
            }

            Assert.Equal(aliveReference, aliveGpu, $"{_definition.Name}, {when}: Particles alive");
            for (var i = 0; i < slots.Length; i++)
            {
                var g = slots[i];
                var r = expected[i];
                var at = $"{_definition.Name}, {when}, slot {i}";
                Assert.Equal(r.Alive, g.Alive, at + ": alive");
                Assert.Near(r.PX, g.Position.X, tolerance, at + ": x");
                Assert.Near(r.PY, g.Position.Y, tolerance, at + ": y");
                Assert.Near(r.PZ, g.Position.Z, tolerance, at + ": z");
                Assert.Near(r.Age, g.Age, tolerance, at + ": age");
                Assert.Near(r.VX, g.Velocity.X, tolerance, at + ": velocity x");
                Assert.Near(r.VY, g.Velocity.Y, tolerance, at + ": velocity y");
                Assert.Near(r.VZ, g.Velocity.Z, tolerance, at + ": velocity z");
                Assert.Near(r.Life, g.Life, tolerance, at + ": lifetime");
                Assert.Near(r.Rotation, g.Rotation, tolerance, at + ": rotation");
                Assert.Near(r.AngularVelocity, g.AngularVelocity, tolerance, at + ": angular velocity");
                Assert.Near(r.Size, g.Size, tolerance, at + ": size");
                Assert.Near(r.R, g.Color.X, tolerance, at + ": red");
                Assert.Near(r.G, g.Color.Y, tolerance, at + ": green");
                Assert.Near(r.B, g.Color.Z, tolerance, at + ": blue");
                Assert.Near(r.A, g.Color.W, tolerance, at + ": alpha");
            }
        }
    }

    /// <summary>A Device with a Particle Renderer over a 64 by 64 target, and the means to run Frames and read the pool and the picture back.</summary>
    private sealed class ParticleRig : IDisposable
    {
        public const int Size = 64;

        private readonly TextureHandle _target;

        public ParticleRig(ImageContext context)
        {
            Device = context.Device;
            var format = Device.ShaderFormat;
            var kernel = new ShaderModuleDescriptor(format, Shaders.ModuleOf("particle-kernel", ParticleKernel.Wgsl, format), "particle kernel");
            var draw = new ShaderModuleDescriptor(format, Shaders.ModuleOf("particle-draw", ParticleDrawShader.Wgsl, format), "particle draw");
            Renderer = new ParticleRenderer(Device, kernel, draw, TextureFormat.Rgba8Unorm, Blocks);
            _target = Device.CreateTexture(new TextureDescriptor(Size, Size, TextureFormat.Rgba8Unorm, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: "particles"));
        }

        public Device Device { get; }

        public ParticleRenderer Renderer { get; }

        /// <summary>Runs one Frame: clears the target to <paramref name="clearTo"/> when drawing, simulates <paramref name="emitters"/> and draws them for an orthographic camera at the origin.</summary>
        public void Frame(ParticleEmitterFrame[] emitters, bool draw, Color clearTo)
        {
            var encoder = Device.CreateCommandEncoder("particles");
            if (draw)
            {
                var clear = encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(_target, LoadOp.Clear, StoreOp.Store, clearTo)], Label: "clear"));
                clear.End();
            }

            Renderer.Simulate(encoder, emitters);
            if (draw)
            {
                var camera = Camera.Orthographic(4);
                var identity = new WorldTransform { Matrix = Matrix4x4.Identity };
                Renderer.Draw(encoder, new ParticleRenderTarget(_target, Size, Size), [new ParticleCameraInput(camera, identity, 1)]);
            }

            encoder.Finish();
            Device.Queue.Submit(encoder);
            Device.EndFrame();
        }

        public ParticleSlot[] Read(int firstSlot, int slots) => ParticleReadback.Parse(Await(Renderer.ReadPool(firstSlot, slots)).Span);

        public byte[] Pixels() => Await(Device.Queue.ReadTexture(_target, 0)).ToArray();

        public void Dispose()
        {
            Renderer.Dispose();
            Device.Destroy(_target);
            Device.EndFrame();
        }

        private ReadOnlyMemory<byte> Await(Readback readback)
        {
            for (var frame = 0; frame < 600 && !readback.IsComplete && !readback.IsFailed; frame++)
            {
                Device.EndFrame();
                if (!readback.IsComplete)
                {
                    System.Threading.Thread.Sleep(1);
                }
            }

            Assert.True(readback.IsComplete, "the readback did not complete: " + string.Join(" | ", Device.TakeDiagnostics()));
            return readback.Data;
        }
    }
#else
    private static void Run(ImageBackendKind kind, Action<object> scenario)
    {
    }

    private static readonly Action<object> BurstUnderGravity = static _ => { };

    private static readonly Action<object> RandomDefinitions = static _ => { };

    private static readonly Action<object> LivingAndDead = static _ => { };

    private static readonly Action<object> BlendModes = static _ => { };
#endif
}
