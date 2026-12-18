---
kind: ticket
title: Physics 2D performance pass
status: resolved
blocked_by: [1]
tags: [ready-for-agent, perf]
created: 2026-12-16
updated: 2026-12-18T02:57:12Z
---

## Question

Parent spec: `showcase-demos/spec`; uses the baseline from ticket 1.

**What to build:** A measured pass over `src/Physics2D` (DynamicTree, manifold and distance functions, contact and joint solvers). The port is checked against Box2D v3 with a near-zero tolerance, so every optimisation must keep results bit-exact, and the pass must say so for each change.

**Acceptance criteria**
- [ ] Each change reports before and after on the Physics 2D baseline scene, with noise quantified.
- [ ] All Box2D Oracle comparisons and Recordings pass without loosening tolerances or re-recording; any exception is recorded with its reason.
- [ ] Hot-path allocations stay at zero, asserted in a Case.

## Answer

Merged to integration/showcase-demos (merge d497a85 of implementer head 4a4dfda; `build.cmd ci` with DOTNETGE_REQUIRE_D3D12=1 exit 0 on 4a4dfda, whose base was the integration tip before the 05/08 merge; Physics code does not overlap those merges, CI on the final integration tip is run separately). PARTLY DONE: the changes are bit-exact and the allocation guarantee is asserted, but no speed-up beyond the noise is demonstrated. Changes: the engine has `Step(dt, collectContacts)` and the Scene passes false (nothing in the ECS layer reads the engine's contact list; `Step(dt)` still builds it for existing Cases); the Scene's Gather checks whether its Entity lists are already sorted and sorts only when not; five new Cases in PerformanceCases.cs (Physics2D 109 to 114); `changes/physics2d-performance-pass.md`; docs/engine/performance.md and the reason in `eng/frame-bench.json` updated; `eng/frame-baseline.json` untouched (the change could not be resolved). Measurement (8 back-to-back before/after pairs at 250, 1,000 and 4,000 bodies, 120 warm-up frames, taken under load on a machine shared with other implementers): best-repeat medians moved -7.3, -6.4 and -5.7 percent, but run-to-run spread is up to 160 percent, so the harness cannot resolve the change; in the paired comparison the new build was faster in 22 of 24 pairs with median ratios 0.952, 0.926 and 0.930 (a consistent direction, not a claimed speed-up). The harness stateHash is identical before and after at all three counts. AC2 done: Oracle comparisons, Recordings and determinism Cases pass with no tolerance changed and nothing re-recorded. AC3 done in the sense of guarding: two new Cases assert exactly 0 bytes over 120 steady-state steps of a 120-box pile (Scene and engine) but they already pass without the change; the allocation lumps from ticket 01 are capacity growth of the engine pools (contacts, constraints, pairs) to their high-water marks, not per-frame garbage, and remain (largest frame at 4,000 bodies 2,555,928 bytes before and after); mean allocation at 4,000 bodies fell from 42,243 to 37,690 B/frame from dropping the contact list. Red-first test: `The_Physics_Scene_asks_the_engine_for_no_contact_list` failed first with 40 contacts; the bit-for-bit and Entity-order Cases are guards that would also pass on the old code. Solver kernels, manifold code and DynamicTree were deliberately not touched. Not verified: frame-bench lane not run, baseline not re-recorded. Follow-ups: Reconcile, Pull and Push still cost about 0.8 ms per frame at 4,000 bodies (chunk-level iteration or ECS lookups, overlaps ticket 10); pre-size engine pools at body creation to move growth lumps out of mid-simulation frames. A quieter machine is needed before any further physics speed-up can be claimed.
