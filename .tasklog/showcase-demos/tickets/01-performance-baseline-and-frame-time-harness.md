---
kind: ticket
title: Performance baseline and frame-time harness
status: resolved
tags: [ready-for-agent, perf]
created: 2026-12-16
updated: 2026-12-18T00:28:18Z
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

## Answer

Merged to integration/showcase-demos (merge 2d26d5b of implementer head aa7d3fe; `build.cmd ci` with DOTNETGE_REQUIRE_D3D12=1 exited 0 on aa7d3fe before this merge, which did not include the merged tickets 02/03 at the time; CI on the merged tip is run separately). The frame-time harness (`tests/DotNetGE.FrameBench*`, lane `eng/Build/FrameBenchLane.cs`, `build.cmd frame-bench`, `--record`, `--history`) measures five scenes (ECS with Command Buffers, Physics 2D, sprites, particles, meshes; the three GPU scenes on Vulkan and D3D12) at three entity counts, reporting median, p95, p99, max, allocations per frame and GC count with hardware identity (CPU, OS, runtime, adapter, driver). Baseline stored in `eng/frame-baseline.json`, tables in `docs/engine/performance.md`. Hot-path allocation budgets in `eng/frame-bench.json` default to 0 with a mandatory reason; setting the sprites/Vulkan budget to 0 made two Cases fail naming the scene and bytes. Noise is quantified over 5 repeats: in the stored baseline the median spread has a median of 34 percent (0.5 to 444 percent) and 5 of 24 results are inside the 25 percent threshold. Unmeasured platforms are listed in every result. Regression alerts (DNGE0425, exit 3) fire only against a comparable same-machine baseline and above the earlier run's spread; failures are DNGE0424; benchmarks never gate a merge (ADR 0027). Not verified: Linux and lavapipe (GPU Cases ran on the real RTX 2060 SUPER only), the nightly job on the self-hosted runner, hosted runners. All timings were taken on a shared machine with up to four other implementers building (the baseline's `load` field says so), so treat the numbers as an upper bound, and the baseline was recorded before tickets 02 and 03 landed. Follow-ups recorded as budgets with reasons: ECS chunk churn (World.AppendRow allocates a Chunk per transient archetype, about 240 B per replaced Entity); Physics 2D allocates lumps up to 2.4 MiB at 4,000 bodies; per-frame constants of 2 to 3 KB on Vulkan and 4 to 8 KB on D3D12; the D3D12 mesh path allocates about 215 B per draw (about 100 collections of every generation in 300 frames at 8,000 instances); D3D12 particles show a p95/p99 tail of about 15 ms with unisolated cause. No changes/ fragment was added (no published package changed).
