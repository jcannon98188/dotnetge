---
kind: feature
packages: DotNetGE.Rhi
---
A `RenderPipelineDescriptor` now carries render state: `CullMode` (`None`, the default, `Front` or `Back`), `FrontFace` (`CounterClockwise`, the default, or `Clockwise`), `DepthBias` (a constant in units of the depth format's smallest step, a slope scale and a clamp, WebGPU's meaning, all zero by default) and `DepthWriteEnabled` (true by default). A pipeline with a depth bias must draw triangles, and the slope scale and clamp must be finite. Nothing changes for a descriptor that sets none of them.
