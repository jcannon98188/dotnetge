---
kind: ticket
title: D3D12 window presentation
status: resolved
blocked_by: [26, 56]
tags: [ready-for-agent]
created: 2026-12-16
updated: 2026-12-16T20:48:52Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0007, 0008, 0033).

**What to build:** D3D12 swapchain presentation to the SDL3 desktop window through the Graphics Service, with surface-loss and resize recovery matching the Vulkan path. Close the D3D12 gaps that would make a presented frame wrong: blend target writes (blended draws are currently unblended), and the DXIL pixel-shader register-linkage workaround where it affects presented output. Run the Graphics Service Cases and the existing image Cases on the D3D12 Backend where a D3D12 adapter exists.

**Acceptance criteria**
- [ ] A Game run through the dev Launcher on Windows with the D3D12 Backend draws a live window with the 2D, 3D and GUI Renderers; resize and minimise recover.
- [ ] Alpha-blended draws render blended on D3D12 and match the Vulkan result within a named tolerance.
- [ ] The D3D12 presentation path runs in a Case with `DOTNETGE_REQUIRE_D3D12` set, and that Case is run, not skipped, on this machine.
- [ ] Surface loss and recreation on D3D12 is exercised by a Case without a debug-layer error where the debug layer is installed.

## Answer

D3D12 window presentation merged (d97f6a0); build.cmd ci exit 0 with DOTNETGE_REQUIRE_D3D12=1, browser lanes running. On the RTX 2060 SUPER: Rhi.D3D12.Tests 111 passed, Rhi.D3D12 Cases 72 passed, image Cases 84 passed, none skipped; presentation tests also pass on WARP. The dev Launcher takes --backend d3d12 (Vulkan stays the default). Alpha blending now works on D3D12 (first-instance root constant, unused leading SV_Position for register linkage, blend writes, front-face winding) and matches Vulkan within named d3d12-* tolerances. A real hidden SDL window test reads a GUI Button back from the backbuffer and recovers from resize, minimise and restore; a destroyed window and an injected Present failure are treated as recoverable surface loss. Not verified: a live 2D or 3D scene on D3D12 (only the GUI Renderer was read back; Crate Dash through the Launcher drew a black window on both backends because it needs baked Assets); the D3D12 debug layer is not installed (needs admin), so validation was requested but never ran and AC4 is unverified against it.
