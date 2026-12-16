---
kind: feature
packages: DotNetGE.Rhi
---
`RenderPipelineDescriptor.Blend` takes a `BlendMode` (`Opaque`, the default, `Alpha`, `Premultiplied` or `Additive`) and the Null, Vulkan and WebGPU Backends apply it to the first color target of the pipeline.
