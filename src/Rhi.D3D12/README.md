# DotNetGE.Rhi.D3D12

The Direct3D 12 Backend (ADR 0008, ADR 0009).

- Layer: `src/` (runtime).
- ADRs: 0008, 0009 (see `docs/adr/`).
- Target: net11.0.
- Shader format: DXIL. `ShaderFormat.Dxil` modules are the packed blob `DxilModule.Pack` makes from one signed DXIL container per entry point (the managed DXIL backend of `DotNetGE.Shaders.Compiler` emits them); the Backend never compiles shaders.
- Not the Windows default yet: `D3D12Policy.IsWindowsDefaultBackend` is false and a Case holds it there. ADR 0009 makes Direct3D 12 the default only once the full managed DXIL backend passes the DXC validator on Windows and Linux CI, matches `dxc` on the derived parts and runs identically on hardware and WARP; flip the constant in the change that meets those gates. Vulkan stays the Windows default until then.
- `D3D12AdapterSource` lists the adapters of feature level 11_0 or better; `D3D12Backend` runs on the best one that meets the requested Limits (discrete before integrated before software), or the one `D3D12BackendOptions.AdapterName` or `DOTNETGE_D3D12_ADAPTER` names. WARP is "Microsoft Basic Render Driver".
- Executes the RHI's recorded work: encoders are recorded as managed commands and translated into one direct command list per Frame at `EndFrame`, with persistent per-resource state tracking, upload and readback staging, shader-visible descriptor rings per Frame and a root signature of per-group view and sampler tables (space = bind group, register = binding). A fence per Frame keeps `CompletedFrameCount` truthful, which deferred destruction relies on. Device loss (an HRESULT, `GetDeviceRemovedReason` or a Frame that does not finish within 60 seconds) is fatal and surfaces as `DeviceLostException`.
- Limits come from the adapter's resource binding tier and feature level: a tier 1 adapter below feature level 11_1 has 8 UAV slots and no storage textures in the vertex stage, which is below the Baseline, so such an adapter is refused with the shortfall named.
- Interstage linking: Direct3D 12 links a vertex output to a fragment input by register, and the DXIL backend packs a fragment input signature that omits the position from register 0 (as `dxc` does), so a fragment input that reads a varying must also name `@builtin(position)`. See `tests/DotNetGE.Images.Cases/shaders/colored_triangle.wgsl`.
- No presentation yet: the Backend does not implement `IPresentingBackend`; the Windows desktop Game keeps presenting through Vulkan.
- Loads `d3d12.dll` and `dxgi.dll` at run time and fails with a message naming what it could not find. `DOTNETGE_D3D12_VALIDATION=1` turns on the debug layer when the Graphics Tools are installed and adds its messages to the failure of a call.
- Passes the Backend Conformance Suite through `tests/DotNetGE.Rhi.D3D12.Host` (`dotnet run`) and `tests/DotNetGE.Rhi.D3D12.Tests` (MSTest). On a machine without a Direct3D 12 adapter both skip, unless `DOTNETGE_REQUIRE_D3D12=1`, which the Windows CI lane sets (WARP is on every Windows runner). The image Cases of `tests/DotNetGE.Images.Cases` hold its pictures to the Vulkan goldens.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Rhi`, `DotNetGE.Bindings.D3D12`
