---
kind: ticket
title: 2D tilemaps and lighting
status: resolved
blocked_by: [12, 21]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T12:18:25Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0010, 0020).

**What to build:** Tiled map import, orthogonal, isometric and hex tilemaps, the 2D light hull builder and shader-based 2D lighting.

**Acceptance criteria**
- [ ] A Tiled map in each projection imports and renders; image tests match goldens within named tolerances.
- [ ] Hull builder output matches a reference on random polygon inputs.
- [ ] Lit scene image test matches its golden.

## Answer

Implemented on integration/engine-v1-build, merged as bf43fa9 (clean). Full `.\build.cmd ci` on the merged tip exited 0 on the first run. 2D tilemaps and lighting: a Tiled map imports and renders in each projection (orthogonal with all eight flips, isometric, hexagonal), each with a golden plus hand-worked pixel checks within the named `tilemap-*` tolerances. The hull builder is checked against a reference on random polygon inputs. The lit scene has a golden and hand-worked probes (point falloff, spot cone, shadow, crate texel). Content, Graphics and Renderer2D ran on CoreCLR, NativeAOT and Mono WASM; Images.Vulkan is 54 Cases. Goldens were re-recorded on lavapipe (WSL Ubuntu): the three tilemap goldens are byte-identical to NVIDIA, and `lit` differs in 172 of 4096 texels by at most 1 level. No tolerances changed.

Deviations and carry-over:
- No real Tiled app was available, so the maps are hand-written.
- Hulls are rebuilt every frame; concave hulls shade their own interior; every fragment tests every hull edge for each shadow-casting light.
- Tile animations are not read from Tiled maps.
- Browser lane skipped on this machine (no wasm-tools workload).
