# DotNetGE.EngineShaders

The engine's own shaders, compiled when the engine is built.

- Layer: `src/` (runtime).
- ADRs: 0009 (see `docs/adr/`), 0027 (no reflection).
- Target: net11.0.
- What it is: `EngineShaderModules.Get(EngineShader, Device)` (or `Get(EngineShader, ShaderFormat)`) returns the `ShaderModuleDescriptor` of one of the engine's shaders in the format a Backend consumes: SPIR-V for the Vulkan Backend, the packed DXIL containers (`DxilModule`) for the Direct3D 12 Backend, the WGSL source for the browser Backend. A Launcher takes the modules of the renderers it runs from here, so a Game supplies no shader (the Game's own shaders are a Content Pipeline matter). `EngineShader` names them: `Sprite`, `LitSprite`, `Pbr`, `PbrSkinned`, `Shadow`, `ShadowSkinned`, `Gui` (the Debug UI draws through it), `ParticleKernel`, `ParticleDraw` and `ToneMap` (the 3D Renderer's resolve).
- How it is built: before this project compiles, MSBuild runs `tools/Tools.EngineShaders`, which compiles the WGSL that `Renderer2D`, `Renderer3D`, `Gui.Renderer` and `Particles` carry with the Shader Compiler (SPIR-V and DXIL backends) and writes `obj/.../EngineShaderData.g.cs`, plain `ReadOnlySpan<byte>` data that is compiled in. There is no resource lookup and no reflection, so it is NativeAOT and trimming safe (ADR 0027). A shader that does not compile fails the build of this project, and the tool rewrites its file only when the bytes change, so an unchanged shader leaves the project up to date. The tool is referenced to be built first and run; nothing of it or the compiler is linked in.
- Not here: a Game's own shaders, and a shader for a renderer that does not exist yet. The renderers keep their `Wgsl` constants and `Module()` helpers (the browser Backend and the image Cases compile or consume the source directly).
- Ships: yes, as `DotNetGE.EngineShaders`, an `[unstable]` API (the tier file is `PublicAPI.Unshipped.txt`).
- Verified by `tests/DotNetGE.EngineShaders.Tests` (every shader in every format, against what the Shader Compiler makes of the source today) and, on a Vulkan adapter, by `tests/DotNetGE.Rhi.Vulkan.Tests`, which builds every Renderer from the modules.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Rhi`, `DotNetGE.Tools.EngineShaders`
