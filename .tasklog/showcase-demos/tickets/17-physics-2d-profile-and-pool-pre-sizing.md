---
kind: ticket
title: Physics 2D profile and pool pre-sizing
status: claimed
claimed_by: implementer-17
blocked_by: [11]
tags: [ready-for-agent, perf]
created: 2026-12-18
updated: 2026-12-18T04:42:36Z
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
