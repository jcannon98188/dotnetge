# DotNetGE.EngineShaders.Tests

CoreCLR-only tests of the engine's precompiled shaders.

- Role: MSTest on Microsoft.Testing.Platform (ADR 0020, ADR 0009). The build compiles the WGSL that the 2D, 3D, GUI and Particles Renderers carry (the Debug UI draws through the GUI shader) to SPIR-V and DXIL, and `DotNetGE.EngineShaders` carries the modules. These tests ask for every shader in every format a Backend takes: the WGSL module is the source, the SPIR-V module is what the Shader Compiler makes of that source today (so a shader edited without the build running fails), and the DXIL module holds a signed container for each entry point. A test also checks that a module is picked by the shader format of a Device.
- That a real Vulkan adapter accepts the modules, and builds every Renderer from them, is checked by `DotNetGE.Rhi.Vulkan.Tests`.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.EngineShaders`, `DotNetGE.Gui.Renderer`, `DotNetGE.Particles`, `DotNetGE.Renderer2D`, `DotNetGE.Renderer3D`, `DotNetGE.Rhi`, `DotNetGE.Rhi.D3D12`, `DotNetGE.Rhi.Null`, `DotNetGE.Shaders.Compiler`, `MSTest`
