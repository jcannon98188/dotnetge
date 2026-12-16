# DotNetGE.Tools.EngineShaders

The engine shader compiler: compiles the renderers' WGSL to SPIR-V and DXIL at build time.

- Layer: `tools/` (build-time only).
- ADRs: 0009 (see `docs/adr/`), 0027.
- Target: net11.0, an executable: `DotNetGE.Tools.EngineShaders <output.cs>`.
- What it does: compiles every engine shader (the WGSL that `Renderer2D`, `Renderer3D`, `Gui.Renderer` and `Particles` carry) with the Shader Compiler, to SPIR-V and, one container per entry point, to the DXIL pack the Direct3D 12 Backend takes (`DxilModule`), and writes one C# file holding the bytes of the WGSL, SPIR-V and DXIL modules of each. `src/EngineShaders` runs it before it compiles and compiles the file in. The file is rewritten only when its content changes. A shader that does not compile, or does not lower to a format, fails the run with the compiler's diagnostics (exit code 1).
- Adding an engine shader means adding it to the list in `Program.cs` and a member to `EngineShader` in `src/EngineShaders`; the tests of `DotNetGE.EngineShaders.Tests` fail until both are done.
- Adding a project edge means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Gui.Renderer`, `DotNetGE.Particles`, `DotNetGE.Renderer2D`, `DotNetGE.Renderer3D`, `DotNetGE.Rhi.D3D12`, `DotNetGE.Shaders.Compiler`
