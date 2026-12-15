---
kind: ticket
title: Recordings and replay
status: resolved
blocked_by: [7]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T22:38:54Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0016, 0020).

**What to build:** The recorder (stripped from Release builds), the append-only Recording format (start state, Frame Requests and Input Batches, optional expected Platform Commands and World-hash checkpoints), replay on the headless layer over the null Backend's virtual clock, and a committed Recording corpus with a size budget.

**Acceptance criteria**
- [ ] A recorded headless session replays with matching World-hash checkpoints.
- [ ] A Recording from an older record-type version still replays.
- [ ] The recorder is absent from Release builds.
- [ ] A corpus of Recordings runs as committed regression tests.

## Answer

Merged into integration/engine-v1-build (3f06360); build.cmd ci exit 0. Append-only Recording format with start state, frames, expected commands and World-hash checkpoints; recorder and headless replay; four committed Recordings (~10.5 KB) incl. a legacy Frame v1 file from an independent writer; corpus budget check DNGE0025 (256 KiB cap). 17 Recordings Cases pass on CoreCLR, NativeAOT and Mono WASM. Recorder is compiled out of Release builds (verified by a metadata test), so packed packages contain none. Not done: Snapshot start only works before the first Frame and for the default World; portable Cases build Recordings via the Platform seam because AOT/WASM hosts are Release.
