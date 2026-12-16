# DotNetGE.Particles

Cosmetic, GPU-simulated particles (ADR 0014). Depends only on Graphics.

- Layer: `src/` (runtime), an optional package. Target: net11.0.
- Emitter Definitions (`EmitterDefinition`, `EmitterRegistry`): spawn rate, bursts, lifetime and start ranges, shape, local or world space, acceleration, drag, turbulence, up to two plane colliders with restitution, and size and color over life as curves (`ParticleCurve`, `ParticleGradient`) baked to 32-entry tables. A Definition is checked when it is registered.
- The Emitter Component (`Emitter`): unmanaged, one Definition per Emitter. Play state, time, burst timing, per-Frame spawn counts and completion are computed on the CPU from the Definition alone (`EmitterPlayback`); the GPU is never read back in a running Game. A Particle is never an Entity.
- The pool (`ParticlePool`): one GPU pool of 64-slot blocks; an Emitter takes a fixed-capacity ring slice by first fit. An Emitter that cannot get a slice does not spawn and the Update System raises a dev-only warning.
- The renderer (`ParticleRenderer`): `Simulate` is one compute dispatch of the uber kernel (`ParticleKernel`, WGSL) over a per-Emitter table, with no atomics and no indirect arguments; `Draw` is one instanced draw per Emitter over its full slice, the vertex stage collapsing dead slots (`ParticleDrawShader`). The kernel uses a stateless counter-based hash, so the test-only reference simulator (in `tests/DotNetGE.Particles.Cases`) reproduces it.
- Systems (`ParticleSystems.Create`): an exclusive Update System (slices, playback, destroy on complete) and an exclusive Render System (simulate, then draw for every camera).
- Test-only readback: `ParticleRenderer.ReadPool` and `ParticleReadback` exist only where `DOTNETGE_PARTICLE_READBACK` is defined, which is every configuration but Release. They are internal; `DotNetGE.Images.Cases` sees them through `InternalsVisibleTo`. `tests/DotNetGE.Particles.Tests` checks that a Release build lacks them.
- `ParticleKernel.cs` and `ParticleDrawShader.cs` hold raw-string WGSL and are pinned to LF in `.gitattributes`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core.Generators`, `DotNetGE.Graphics`
