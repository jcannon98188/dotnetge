---
kind: ticket
title: Performance baseline and frame-time harness
status: claimed
claimed_by: implementer-01
tags: [ready-for-agent, perf]
created: 2026-12-16
updated: 2026-12-17T22:39:42Z
---

## Question

Parent spec: `showcase-demos/spec`; builds on `engine-v1-build` ticket 54 (Hardware Lane and nightly) and `tests/DotNetGE.Benchmarks`.

**What to build:** Measure before optimising. A repeatable harness that records frame-time (median, p95, p99, max), allocations per frame, and GC counts for fixed synthetic scenes on the real GPU: an ECS iteration/Command scene, a sprite scene, a particle scene, a mesh scene, and a Physics 2D scene. Output is a stored baseline in `eng/benchmarks.json` style (reason recorded for thresholds) and a short results page in `docs/`. Include the hardware identity (adapter, driver, CPU) in every result. Scenes must be deterministic (fixed seeds) and parameterised by entity count so the demos can reuse them.

**Acceptance criteria**
- [ ] Each scene reports median, p95, p99 and max frame time, allocations per frame and GC count, at three entity counts.
- [ ] Results are stored with hardware identity and reproduced from `build.cmd` (a lane or flag), including in the nightly run.
- [ ] A frame that allocates on the hot path is reported as a failure in a Case, not just a number.
- [ ] Noise is quantified (repeat-run spread) so later tickets can tell a real change from jitter.
- [ ] Anything not measurable on this machine (Linux, arm64, browser) is listed as unmeasured, not omitted.
