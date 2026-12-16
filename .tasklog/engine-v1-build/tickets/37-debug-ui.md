---
kind: ticket
title: Debug UI
status: resolved
blocked_by: [36]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T16:42:19Z
---

## Question

Parent spec: `engine-architecture/spec` (ADR 0012).

**What to build:** The immediate-mode Debug UI, stripped from Release builds.

**Acceptance criteria**
- [ ] Debug UI renders an inspector panel in a debug build; image test matches a golden.
- [ ] The Debug UI is absent from Release builds.

## Answer

Implemented on integration/engine-v1-build, merged as de41f94 (clean). Full `.\build.cmd ci` on the merged tip exited 0 on the first run. Debug UI: the new `debugui` Vulkan image scene shows three panels (frame time, world inspector, entity browser) and passes against its golden and against hand-worked probes (window edges and heights, graph bars, the highlighted button); the golden was recorded on lavapipe (WSL Ubuntu) and also passes on the RTX 2060 SUPER, with the measured cross-adapter delta (23447 of 172672 texels, at most 2 steps) recorded in the `debugui-channel` tolerance reason. The Release assembly has no Debug UI types (checked by `DotNetGE.DebugUi.Tests`). The DebugUi suite's 39 Cases passed on CoreCLR, NativeAOT and Mono WASM; Images.Vulkan is 64 Cases with 0 skipped. Core gains `Chunk.GetRowBytes`, and Gui.Renderer gains `IGuiCommandSource` and literal text. The change fragment is `changes/0037-debug-ui.md`, kind `spi`. The Release-build tests in DebugUi, Particles and Recordings now take a named mutex, because parallel runs raced on `obj\Release`.

Carry-over: the Images Cases compile the DebugUi source in directly with `DOTNETGE_DEBUGUI` defined (no project reference). Browser lane skipped on this machine (no wasm-tools workload).
