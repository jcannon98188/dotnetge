---
kind: spi
packages: DotNetGE.Graphics, DotNetGE.Renderer3D, DotNetGE.EngineShaders
---
The 3D Renderer draws in high dynamic range and tone maps on resolve (ADR 0039). For each camera the `MeshRenderer` lights its meshes into an `Rgba16Float` target rented from the Graphics Service's transient-texture pool (once per Frame, not allocated again), then draws one fullscreen pass over the presentation target that applies the exposure and an ACES tone-mapping curve. The camera's clear colour is not tone mapped. A camera that draws now makes two passes, and `MeshRenderStats.Passes` counts both. The 2D Renderer is unchanged and ignores the exposure.

`Camera.ExposureStops` is the camera's exposure in photographic stops: the light is multiplied by 2 to the power of it before the curve, and 0, the default, leaves the level alone. The `MeshRenderer` constructor takes a new `toneMapShader` module after `shadowShader`; `ToneMapShader` carries its WGSL source and `Module()`, and `EngineShader.ToneMap` fetches it precompiled for SPIR-V and DXIL, so a Game that builds a `MeshRenderer` passes `EngineShaderModules.Get(EngineShader.ToneMap, device)`. Every 3D image changes: mid-tones are lifted and light above 1 rolls off instead of clipping, so goldens of 3D scenes have to be recorded again.
