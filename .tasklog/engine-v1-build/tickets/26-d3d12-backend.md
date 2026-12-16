---
kind: ticket
title: D3D12 Backend
status: resolved
blocked_by: [13, 15, 25]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T10:22:02Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0008, 0009).

**What to build:** D3D12 bindings (DXIL gate, hand-written DXGI) and the D3D12 Backend. It becomes the Windows default only once the DXIL gates pass.

**Acceptance criteria**
- [ ] The Backend passes the Backend Conformance Suite on WARP.
- [ ] Image tests on WARP match goldens from the Vulkan reference Backend within named tolerances.
- [ ] The Windows default Backend stays Vulkan until the DXIL gates pass in CI.

## Answer

Implemented on integration/engine-v1-build, merged as 474b37a. Full `.\build.cmd ci` on the merged tip exited 0. Rhi.D3D12 Conformance passed 72/72 on WARP and NVIDIA, the 6 `d3d12-*` image Cases passed, and the D3D12 unit tests passed 98/98. Vulkan stays the Windows default via `D3D12Policy.IsWindowsDefaultBackend` (const false).

Deviations and carry-over:
- Hand-written `Bindings.D3D12` instead of Tools.Bindgen (departs from ADR 0007).
- No presentation.
- DXIL pixel-shader inputs at register 0 conflict with the vertex position at register 0 (E_INVALIDARG). Workaround: the `colored_triangle.wgsl` fragment declares `@builtin(position)`. The real fix belongs to the DXIL backend (ticket 25's area).
- Vertex/fragment shaders not run on WARP; the debug layer is not installed.
- Merge Gate sets `DOTNETGE_REQUIRE_D3D12` for win-x64, never run on GitHub. It was not set in the local run, although the adapter was found.
