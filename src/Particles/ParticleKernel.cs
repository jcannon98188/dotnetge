using System.Text;
using DotNetGE.Rhi;

namespace DotNetGE.Particles;

/// <summary>
/// The uber simulation kernel as WGSL source (ADR 0014, ADR 0009). Engine shaders ship precompiled and the Shader Compiler that does it is build tooling, so a Game takes the SPIR-V or DXIL of this source
/// from its build and gives the module to <see cref="ParticleRenderer"/>; on the browser Backend the source itself is the module (<see cref="Module"/>). One dispatch a Frame runs one workgroup per block
/// of the pool. A workgroup finds its Emitter in the block-owner table and the Emitter's parameters in the per-Emitter table the CPU wrote, then each of its 64 invocations looks after one slot: it clears it
/// when the Emitter's slice is new, gives it a new Particle when the slot's spawn index falls in this Frame's spawns, and otherwise moves the Particle that is alive in it one step. There are no atomics, no
/// indirect arguments and no readback: which slots spawn follows from the spawn start and count the CPU computed, and every random number is a stateless hash of the seed, the spawn index and a stream.
/// </summary>
[UnstableApi]
public static class ParticleKernel
{
    /// <summary>The entry point.</summary>
    public const string Entry = "simulate";

    /// <summary>The WGSL source.</summary>
    public const string Wgsl = """
        // The Particle simulation kernel (ADR 0014). Group 0: the per-Emitter table (read-only storage), the block-owner table (read-only storage, the Emitter's index plus one or 0) and the
        // pool (read-write storage). Matrices are System.Numerics' row-vector matrices uploaded as they are, which WGSL reads as their transposes, so 'matrix * column' here is 'row * matrix' there.

        struct Emitter {
            slice : vec4<u32>,   // first slot of the slice, capacity, spawn start, spawn count
            setup : vec4<u32>,   // seed, flags (1 clears the slice, 2 simulates in local space), plane count, shape
            motion : vec4<f32>,  // step in seconds, drag, restitution, turbulence strength
            accel : vec4<f32>,   // acceleration, turbulence frequency
            turb : vec4<f32>,    // turbulence scroll, emitter time
            lives : vec4<f32>,   // lifetime min and max, speed min and max
            sizes : vec4<f32>,   // size min and max, rotation min and max
            spins : vec4<f32>,   // angular velocity min and max
            shapes : vec4<f32>,  // shape size
            color_a : vec4<f32>,
            color_b : vec4<f32>,
            plane0 : vec4<f32>,  // normal, offset
            plane1 : vec4<f32>,
            look : vec4<f32>,    // velocity stretch, flipbook columns, flipbook rows, blend
            world : mat4x4<f32>,
        }

        // A slot: a = position and age, b = velocity and lifetime, c = rotation, angular velocity and start size, d = start color. A slot is alive while its age is under its lifetime.
        struct Particle {
            a : vec4<f32>,
            b : vec4<f32>,
            c : vec4<f32>,
            d : vec4<f32>,
        }

        @group(0) @binding(0) var<storage, read> emitters : array<Emitter>;
        @group(0) @binding(1) var<storage, read> owners : array<u32>;
        @group(0) @binding(2) var<storage, read_write> pool : array<Particle>;

        fn pcg(v : u32) -> u32 {
            let state = v * 747796405u + 2891336453u;
            let word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
            return (word >> 22u) ^ word;
        }

        fn rand(seed : u32, index : u32, stream : u32) -> f32 {
            return f32(pcg(seed + pcg(index + pcg(stream))) >> 8u) * (1.0 / 16777216.0);
        }

        fn unit_sphere(a : f32, b : f32) -> vec3<f32> {
            let z = 2.0 * a - 1.0;
            let s = sqrt(max(0.0, 1.0 - z * z));
            let phi = 6.2831855 * b;
            return vec3<f32>(s * cos(phi), s * sin(phi), z);
        }

        fn spawn(which : u32, index : u32) -> Particle {
            let e = emitters[which];
            let seed = e.setup.x;
            let life = e.lives.x + (e.lives.y - e.lives.x) * rand(seed, index, 0u);
            let speed = e.lives.z + (e.lives.w - e.lives.z) * rand(seed, index, 1u);
            let size = e.sizes.x + (e.sizes.y - e.sizes.x) * rand(seed, index, 2u);
            let rotation = e.sizes.z + (e.sizes.w - e.sizes.z) * rand(seed, index, 3u);
            let spin = e.spins.x + (e.spins.y - e.spins.x) * rand(seed, index, 4u);
            let color = e.color_a + (e.color_b - e.color_a) * rand(seed, index, 5u);
            let kind = e.setup.w;
            let extent = e.shapes.xyz;
            var position = vec3<f32>(0.0, 0.0, 0.0);
            var direction = vec3<f32>(0.0, 1.0, 0.0);
            if (kind == 1u) {
                position = vec3<f32>((2.0 * rand(seed, index, 6u) - 1.0) * extent.x, 0.0, 0.0);
            } else if (kind == 2u) {
                position = vec3<f32>((2.0 * rand(seed, index, 6u) - 1.0) * extent.x, (2.0 * rand(seed, index, 7u) - 1.0) * extent.y, 0.0);
            } else if (kind == 3u) {
                position = vec3<f32>(
                    (2.0 * rand(seed, index, 6u) - 1.0) * extent.x,
                    (2.0 * rand(seed, index, 7u) - 1.0) * extent.y,
                    (2.0 * rand(seed, index, 8u) - 1.0) * extent.z);
                direction = unit_sphere(rand(seed, index, 9u), rand(seed, index, 10u));
            } else if (kind == 4u) {
                let radius = extent.x * sqrt(rand(seed, index, 6u));
                let angle = 6.2831855 * rand(seed, index, 7u);
                position = vec3<f32>(radius * cos(angle), radius * sin(angle), 0.0);
            } else if (kind == 5u) {
                direction = unit_sphere(rand(seed, index, 6u), rand(seed, index, 7u));
                position = direction * extent.x;
            } else if (kind == 6u) {
                let theta = extent.y * rand(seed, index, 6u);
                let phi = 6.2831855 * rand(seed, index, 7u);
                direction = vec3<f32>(sin(theta) * cos(phi), cos(theta), sin(theta) * sin(phi));
            } else {
                direction = unit_sphere(rand(seed, index, 6u), rand(seed, index, 7u));
            }

            var velocity = direction * speed;
            if ((e.setup.y & 2u) == 0u) {
                position = (e.world * vec4<f32>(position, 1.0)).xyz;
                velocity = (e.world * vec4<f32>(velocity, 0.0)).xyz;
            }

            var p : Particle;
            p.a = vec4<f32>(position, 0.0);
            p.b = vec4<f32>(velocity, life);
            p.c = vec4<f32>(rotation, spin, size, 0.0);
            p.d = color;
            return p;
        }

        fn bounce(plane : vec4<f32>, position : vec3<f32>, velocity : vec3<f32>, restitution : f32) -> array<vec3<f32>, 2> {
            let n = plane.xyz;
            let distance = dot(n, position) - plane.w;
            var out_position = position;
            var out_velocity = velocity;
            if (distance < 0.0) {
                out_position = position - n * distance;
                let into = dot(velocity, n);
                if (into < 0.0) {
                    out_velocity = velocity - n * (into * (1.0 + restitution));
                }
            }

            return array<vec3<f32>, 2>(out_position, out_velocity);
        }

        fn advance(which : u32, particle : Particle) -> Particle {
            let e = emitters[which];
            let dt = e.motion.x;
            var position = particle.a.xyz;
            var velocity = particle.b.xyz;
            var acceleration = e.accel.xyz;
            if (e.motion.w != 0.0) {
                let frequency = e.accel.w;
                let drift = e.turb.x * e.turb.y;
                acceleration = acceleration + e.motion.w * vec3<f32>(
                    sin(frequency * position.y + drift + 1.3),
                    sin(frequency * position.z + drift + 2.1),
                    sin(frequency * position.x + drift + 0.7));
            }

            position = position + velocity * dt + acceleration * (0.5 * dt * dt);
            velocity = (velocity + acceleration * dt) / (1.0 + e.motion.y * dt);
            if (e.setup.z > 0u) {
                let hit = bounce(e.plane0, position, velocity, e.motion.z);
                position = hit[0];
                velocity = hit[1];
            }

            if (e.setup.z > 1u) {
                let hit = bounce(e.plane1, position, velocity, e.motion.z);
                position = hit[0];
                velocity = hit[1];
            }

            var p = particle;
            p.a = vec4<f32>(position, particle.a.w + dt);
            p.b = vec4<f32>(velocity, particle.b.w);
            p.c = vec4<f32>(particle.c.x + particle.c.y * dt, particle.c.y, particle.c.z, particle.c.w);
            return p;
        }

        @compute @workgroup_size(64)
        fn simulate(@builtin(workgroup_id) block : vec3<u32>, @builtin(local_invocation_id) lane : vec3<u32>) {
            let owner = owners[block.x];
            if (owner == 0u) {
                return;
            }

            let which = owner - 1u;
            let e = emitters[which];
            let slot = block.x * 64u + lane.x;
            let capacity = e.slice.y;
            let relative = slot - e.slice.x;
            var p = pool[slot];
            if ((e.setup.y & 1u) != 0u) {
                p.a = vec4<f32>(0.0, 0.0, 0.0, 0.0);
                p.b = vec4<f32>(0.0, 0.0, 0.0, 0.0);
                p.c = vec4<f32>(0.0, 0.0, 0.0, 0.0);
                p.d = vec4<f32>(0.0, 0.0, 0.0, 0.0);
            }

            let k = (relative + capacity - (e.slice.z % capacity)) % capacity;
            if (k < e.slice.w) {
                p = spawn(which, e.slice.z + k);
            } else if (p.a.w < p.b.w) {
                p = advance(which, p);
            }

            pool[slot] = p;
        }
        """;

    /// <summary>The kernel as a module for the browser Backend, which takes WGSL source.</summary>
    public static ShaderModuleDescriptor Module() => new(ShaderFormat.Wgsl, Encoding.UTF8.GetBytes(Wgsl), "particle kernel");
}
