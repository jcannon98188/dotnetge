---
kind: spi
packages: DotNetGE.Particles
---
Adds `ParticleRenderer.IsReady`, an Unstable (SPI) member that is true once the renderer's pipelines are ready on the Device (`Device.IsPipelineReady`). The Particle Update System reads it and does nothing in a Frame where it is false, so a burst an Emitter spawns before a browser has made the pipelines is carried by the first step that can be simulated and is not lost.
