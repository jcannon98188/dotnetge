---
kind: ticket
title: D3D12 window presentation
status: open
blocked_by: [26, 56]
tags: [ready-for-agent]
created: 2026-12-16
updated: 2026-12-16
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0007, 0008, 0033).

**What to build:** D3D12 swapchain presentation to the SDL3 desktop window through the Graphics Service, with surface-loss and resize recovery matching the Vulkan path. Close the D3D12 gaps that would make a presented frame wrong: blend target writes (blended draws are currently unblended), and the DXIL pixel-shader register-linkage workaround where it affects presented output. Run the Graphics Service Cases and the existing image Cases on the D3D12 Backend where a D3D12 adapter exists.

**Acceptance criteria**
- [ ] A Game run through the dev Launcher on Windows with the D3D12 Backend draws a live window with the 2D, 3D and GUI Renderers; resize and minimise recover.
- [ ] Alpha-blended draws render blended on D3D12 and match the Vulkan result within a named tolerance.
- [ ] The D3D12 presentation path runs in a Case with `DOTNETGE_REQUIRE_D3D12` set, and that Case is run, not skipped, on this machine.
- [ ] Surface loss and recreation on D3D12 is exercised by a Case without a debug-layer error where the debug layer is installed.
