---
kind: spi
packages: DotNetGE.Particles
---
Adds the particles package (ADR 0014). `EmitterDefinition`, `EmitterRegistry`, `ParticleCurve` and `ParticleGradient` describe an Emitter; the `Emitter` Component plays one Definition, with its play state, time, spawn counts and completion computed on the CPU by `EmitterPlayback`. `ParticlePool` hands out fixed-capacity ring slices of one GPU pool, `ParticleRenderer` runs the uber compute kernel (`ParticleKernel`) in one dispatch per Frame and draws every Emitter with one instanced draw (`ParticleDrawShader`), and `ParticleSystems.Create` returns the Update and Render Systems. The test-only readback hook (`ParticleReadback`, `ParticleRenderer.ReadPool`) is internal and is compiled out of Release builds.
