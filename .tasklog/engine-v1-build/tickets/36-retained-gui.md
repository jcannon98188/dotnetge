---
kind: ticket
title: Retained GUI
status: resolved
blocked_by: [14, 21, 33, 35]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T10:46:27Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0012, 0031, 0033). Large ticket; split by node model / input routing / renderer if it overflows a context window.

**What to build:** The ECS-native retained GUI: nodes as Entities, Style and Theme assets, Events, consume-based input routing, focus navigation, and the GUI Renderer.

**Acceptance criteria**
- [ ] A GUI scene lays out and renders; image tests match goldens on software adapters.
- [ ] Recordings drive focus navigation and input consumption deterministically.
- [ ] GUI nodes survive Snapshot restore.

## Answer

Implemented on integration/engine-v1-build, merged as 4bbe72c plus fix dc14ef8 (Images.Vulkan Case count set to 27 after both sides added 6 Cases). Full `.\build.cmd ci` on the merged tip exited 0, and the Images.Vulkan lane passed all 27. Retained GUI: Style and Theme, the GUI Renderer and the GUI scene image Cases. `DotNetGE.Gui` needed `Core.Generators` added to the dependency allow-list in `eng/dependencies.json` and `src/Gui/README.md`. The change fragment is `changes/0036-retained-gui.md`, kind `spi`. The GUI golden was recorded on lavapipe and also passes on the RTX 2060 SUPER.

Carry-over: text input editing (ticket 38), 9-slice images, MTSDF text, Themes as assets. Browser lane skipped on this machine (no wasm-tools workload). The `sdl3-win-x64` Oracle download failure was transient and may recur.
