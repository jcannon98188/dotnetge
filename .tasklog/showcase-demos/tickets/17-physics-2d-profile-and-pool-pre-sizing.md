---
kind: ticket
title: Physics 2D profile and pool pre-sizing
status: resolved
blocked_by: [11]
tags: [ready-for-agent, perf]
created: 2026-12-18
updated: 2026-12-18T06:01:21Z
---

## Question

Parent spec: `showcase-demos/spec`; follows ticket 12 (Physics 2D performance pass), which found no speed-up above the noise, and the baseline in `docs/engine/performance.md`.

**Problem:** The `physics2d` baseline scene takes a median 9.2 ms at 4,000 bodies (about 2 µs per body) with a p99 of 22.8 ms and a 2.4 MiB allocation on its largest frame (one generation 2 collection). At 1,000 bodies it takes 1.25 ms. We have no breakdown of where the 9.2 ms goes and no comparison against a mature solver.

**What to build:** (1) Profile one step at 1,000 and 4,000 bodies and split the time into broadphase, narrowphase, contact preparation, solver iterations, integration and anything else, with the split recorded in `docs/engine/performance.md`. (2) Pre-size the World's pools from a stated hint so a step after warm-up never grows a pool, and remove the 2.4 MiB frame and the generation 2 collection. (3) Choose the next optimisation from the profile and implement it only if the profile supports it: for example parallel solving of independent islands, cheaper contact caching, or a tighter broadphase. A change that cannot be shown to beat the noise is not kept. (4) If a Box2D oracle is available by then, run the same scene in it on the same machine and report the ratio; otherwise list the comparison as unmeasured.

**Acceptance criteria**
- [ ] A per-phase time split for 1,000 and 4,000 bodies is recorded, with the load stated.
- [ ] After warm-up the `physics2d` scene allocates 0 B on every frame at every count, and the budget in `eng/frame-bench.json` is tightened with its reason.
- [ ] Every optimisation cites the phase it targets and reports before and after, with noise quantified.
- [ ] The 4,000-body p99 is reported before and after, and the ticket states honestly whether a target was met.
- [ ] Behaviour is unchanged: the existing Physics 2D Cases, Recordings and determinism checks pass, or each change has a recorded reason.
- [ ] The Box2D comparison is reported or listed as unmeasured.

## Follow-ups

Find the cause of the one-off NativeAOT allocation. Candidates for a future speed-up are listed in the Physics 2D section of `docs/engine/performance.md`.

## Answer

Done on branch `worktree-agent-a98c86bb5d7824ef9` (7c272e0), merged to `integration/showcase-demos`. Full CI exit 0 on that commit. All timings taken under load on the shared i9-9900KF machine.

- Profile: `docs/engine/performance.md` has the per-phase split at 1,000 and 4,000 bodies (`DOTNETGE_FRAME_SPLIT=1`, new internal opt-in `StepProfile2D`). At 4,000 bodies the phases sum to 7.56 ms: narrowphase 27 percent, solver 39, broad phase 18, the Scene's own phases 10.
- Allocation: `PhysicsWorld2D.Reserve` sizes the pools from the Scene's Body, Collider and Joint counts (`PhysicsScene2D.Reconcile` calls it). Every frame allocates 0 B at 250, 1,000 and 4,000 bodies after warm-up, no collections; the 2.4 MiB frame is gone. The `physics2d` entry is removed from `eng/frame-bench.json` so the default 0 B applies, and a new FrameBench Case asserts it. Red check: with the Scene's `Reserve` call disabled the Scene Case fails with 705,752 B at step 110.
- Speed: no further optimisation was made because the profile is flat (largest remaining Scene phase, Reconcile, is 6 percent). The 4,000-body p99 was 8.377 ms [7.389..8.920] unsized and 8.719 ms [8.253..9.930] sized: the ranges overlap, as do median, p95 and max. No speed claim.
- Behaviour: seven recorded scenes compared bit for bit unsized, sized before and sized after creating bodies; all 119 Physics2D Cases pass on CoreCLR, WebAssembly and NativeAOT; Recordings unchanged, no new `PhysicsSettings2D` field.
- Box2D comparison: unmeasured, no Box2D build is available to the repo.

Not verified: an unexplained one-off NativeAOT allocation of 2 to 7 KB in an early step of the Scene pool Case, only in the full suite and not on CoreCLR or WebAssembly (the Case now warms 30 steps before counting; 5 of 5 AOT runs and CI passed); growth from bodies created and destroyed every step or from islands that sleep and wake was not measured; not run in a browser, on Linux or on arm64.
