---
kind: ticket
title: Platform Layer Conformance Suite and out-of-tree sample
status: resolved
blocked_by: [6]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T19:24:50Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0016, 0020, 0033).

**What to build:** The shipped Platform Layer Conformance Suite package with lifecycle Cases (final `Suspending` Frame, Storage write completion and atomic replace, zero-size Surface, Frames withheld while suspended), plus a callback-driven stub layer in an out-of-tree sample built from packed packages only, whose `Run` returns early.

**Acceptance criteria**
- [ ] The managed headless layer passes the suite.
- [ ] The out-of-tree stub layer builds from packed packages only and passes the suite.
- [ ] A deliberately broken layer fails the named lifecycle Cases.

## Answer

Merged into integration/engine-v1-build (6c82c27). Shipped Platform Layer Conformance Suite (16 Cases covering final Suspending Frame, Storage atomic replace/completion, zero-size Surface, no Frames while suspended), passing on the headless layer on CoreCLR/NativeAOT/WASM; out-of-tree samples/PlatformLayer.Stub built from packed packages only, with 8 deliberate defects each caught (sample lane in ci). Core SPI grew append-only: StorageArea/StorageStatus, PlatformService.Read/WriteStorage, Resumed event. Real platform layers will need their own harness.
