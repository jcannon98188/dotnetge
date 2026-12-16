# DotNetGE.Particles.Tests

CoreCLR-only tests of the Particles package that the portable Cases cannot make.

- Role: MSTest on Microsoft.Testing.Platform (ADR 0020, ADR 0021). `ReleaseBuildTests` builds `src/Particles` in Release into a temporary folder and checks, from its metadata, that the test-only readback hook (`ParticleReadback`, `ParticleSlot` and `ParticleRenderer.ReadPool`) is absent while the renderer itself is not (ADR 0014). In a non-Release run it also checks that this build of Particles does have the hook, so the Case is not satisfied by a package that never had one. The hook is compiled only where `DOTNETGE_PARTICLE_READBACK` is defined, which is every configuration but Release.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Particles`, `MSTest`
