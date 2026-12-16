# DotNetGE.Rhi.D3D12.Tests

Tests of the Direct3D 12 Backend: a generated MSTest adapter runs the RHI Conformance Suite against it, and the tests written here cover what the shipped suite cannot: the mapping from Direct3D 12 binding tier, feature level and memory to RHI Limits, the DXIL module pack, the DXIL the Conformance Suite embeds against what the managed DXIL backend emits today (`DOTNETGE_REWRITE_DXIL=1` rewrites the files), the adapter list, the policy that keeps Vulkan the Windows default until the DXIL gates pass (ADR 0009), device loss as a fatal, clearly worded `DeviceLostException`, window presentation (`PresentationTests`: a flip-model swapchain on a hidden Win32 window, read-back of the backbuffer, resize, minimise, a destroyed window and an injected Present failure as recoverable surface loss) and the Graphics Service over the Backend (`GraphicsServiceTests`, validation requested).

- Role: CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0020, ADR 0021). The Backend tests need Windows with Direct3D 12 and are inconclusive without it, unless `DOTNETGE_REQUIRE_D3D12=1`, which makes that a failure. `DOTNETGE_D3D12_ADAPTER` picks the adapter; CI names WARP, "Microsoft Basic Render Driver".
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Bindings.D3D12`, `DotNetGE.Conformance.Rhi`, `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Rhi`, `DotNetGE.Rhi.D3D12`, `DotNetGE.Shaders.Compiler`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`, `MSTest`
