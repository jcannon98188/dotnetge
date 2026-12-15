---
kind: ticket
title: Headless Game host
status: resolved
blocked_by: [5]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T18:44:36Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0001, 0007, 0016, 0033).

**What to build:** The tick-driven Game, Services, the Frame Request and Input Batch types, and the managed headless Platform Layer with a virtual clock. Supports fixed and variable updates with the configurable Fixed Update catch-up cap (excess time dropped) and multiple Worlds.

**Acceptance criteria**
- [ ] A headless Game runs N Frames deterministically on the virtual clock.
- [ ] The catch-up cap invariant holds: a large delta runs at most the cap and drops the rest.
- [ ] `Run` need not block or return; the Game thread is whichever thread calls `Frame`.
- [ ] Two Worlds run in one Game independently.

## Answer

Merged into integration/engine-v1-build (843f0cf). Headless Game host: Game, GameOptions, Services, TimeService, PlatformService, FrameRequest/InputBatch, IPlatformLayer/PlatformCommand (Unstable), HeadlessPlatformLayer on a virtual clock, catch-up cap, multi-World Game; Platform.Headless suite 32/32 on CoreCLR/NativeAOT/WASM. Also fixed Api.Analyzers ignoring member-level [UnstableApi]. FixedUpdatesPerSecond limited to whole Hz 1-1000. Three change fragments share the 0006- prefix (names distinct; README doesn't require unique numbers).
