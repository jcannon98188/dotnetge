---
kind: ticket
title: GUI tweens
status: resolved
blocked_by: [36, 42]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T11:52:43Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0012, 0015).

**What to build:** Unscaled-time GUI tweens built on the shared sampling library.

**Acceptance criteria**
- [ ] Tweens advance on unscaled time and are unaffected by game time scaling.
- [ ] Tween values match a reference over random curves.

## Answer

Implemented on integration/engine-v1-build, merged as 360696b (clean). Full `.\build.cmd ci` on the merged tip exited 0 on the first run. GUI tweens run on unscaled time: games whose game clock is scaled 0, 1 and 4 show the same tween progress and the same finish Frame. Tween values match a naive reference over 300 random curves per seed (`GuiTweenCases.cs`). GuiLayout passed 73/73 and GuiRenderer 29/29 on CoreCLR, NativeAOT and Mono WASM.

Deviations and carry-over:
- Time Service has no time scale in V1, so game-time scaling is modelled by a probe clock in the Cases.
- Transforms are visual only; layout and hit testing ignore them.
- One tween per node.
- Opacity and scale are held at `1e-6` because 0 means "unset".
- Style-state transitions are not implemented.
- Browser lane skipped on this machine (no wasm-tools workload).
