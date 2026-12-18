# DotNetGE.Graphics.Cases

The start-up suite: the Requirement check of ADR 0022 against fake adapters on the null Backend, tested through the public API only.

- Role: ADR 0020's "fake Backends for Requirement checks". `NullBackend` takes a fake adapter profile (`NullBackendOptions.Adapters`), so every Reason Code and the adapter choice are tested headlessly, on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Graphics.Cases.Host` and `.Host.Wasm`).
- Covers: `StartupCheck.Select` (adapter filtering and ranking, the Device's Feature Set and Limits, `no-gpu-api`, `no-suitable-adapter`, `feature-missing`, `limit-too-low`), an adapter with ASTC and no BC, the Reason Code names, and reporting a Start-up Failure through the Platform Layer's start-up presenter (`StartupPresenter`), including `version-mismatch`.
- Also covers the baked Shader format (`ShaderAssetCases`, engine-v1-build/52): the documented byte layout, write and parse round trips (a fixed example and random Shaders), Variant selection and refusal of every truncation, a wrong magic or version and trailing bytes.
- The generator half of ADR 0022 (merging, the build-time Feature check, the Boot Manifest) is tested by golden and diagnostic tests in `tests/DotNetGE.Launcher.Generators.Tests`.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Graphics.Startup`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Also covers the sprite assets (ADR 0023): real atlases baked by the Content Build load as `SpriteAsset`s with the right frames, textures and samplers, and a block-compressed page is uploaded as blocks to a Device with `texture-compression-bc` and decoded to RGBA8, RG8 or R8 for one without it, with every level read back and compared with an independent reference decoder (ADR 0037); a BC6H page fails with a message that names the format.

Allowed references: `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Platform.Headless`, `DotNetGE.Rhi`, `DotNetGE.Rhi.Null`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
