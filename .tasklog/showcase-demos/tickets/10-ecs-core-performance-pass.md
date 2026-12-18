---
kind: ticket
title: ECS core performance pass
status: resolved
blocked_by: [1, 15]
tags: [ready-for-agent, perf]
created: 2026-12-16
updated: 2026-12-18T03:13:19Z
---

## Question

Parent spec: `showcase-demos/spec`; uses the baseline from ticket 1.

**What to build:** A measured performance pass over the ECS core (`src/Core`, `src/Core.Generators/SystemGenerator.cs`): query iteration, archetype and chunk layout, Command application, change detection, Snapshot and World-hash cost, and the generated System loops. Profile first, change only what the baseline shows, and keep determinism: Snapshots, hashes and Recordings must stay bit-identical unless a change is recorded with its reason.

**Acceptance criteria**
- [ ] Every change cites the baseline number it targets and reports before and after on the same hardware, with noise quantified.
- [ ] Hot-path allocations per frame are zero in the baseline scenes, asserted in a Case.
- [ ] All existing Cases, Snapshot hashes and Recordings still pass without re-recording, or each re-record has a recorded reason.
- [ ] Changes that did not help are listed as tried and reverted.

## Answer

Merged to integration/showcase-demos (merge ae5f65a of implementer head c02c2f7; `build.cmd ci` with DOTNETGE_REQUIRE_D3D12=1 exit 0 on c02c2f7; the only merge conflict was docs/engine/performance.md, resolved by keeping ticket 12's Physics 2D finding and ticket 10's ECS-fixed finding; CI on the merged tip is run separately). Profile: the `ecs` scene's allocation and most of its time came from structural churn (replacing Entities); query iteration is linear and bandwidth-bound (about 0.73 ns per Entity, about 0.2 us fixed per System) and was left alone. Fix: an archetype keeps the one chunk it emptied last as a zeroed spare, and World free-list blocks are all zero, so renting one skips the 16 KB clear (ADR 0041). Medians (alternating before/after, six runs each, five repeats of 300 frames, under load on a shared machine): 10,000 Entities 0.108 to 0.046 ms (ratio 0.43), 100,000 1.20 to 0.480 ms (0.40), 400,000 4.97 to 2.48 ms (0.50); ranges do not overlap at any count (run spread 3 to 71 percent); a bare Create / Add x3 / Destroy loop went from 3.22 to 0.76 ms per 4,000 Entities. Allocation per frame went from 24 KB, 240 KB, 960 KB to 0 B; the new Case `The_ECS_scene_allocates_nothing_in_a_frame_that_replaces_entities` asserts this (also unoptimised) and found a second source (foreach enumerators in SystemBatch.BumpWrites and Matches, now index loops); the `ecs` budget was removed from eng/frame-bench.json so the default of zero applies; only the `ecs` scene of eng/frame-baseline.json was re-recorded. Core Cases 157 of 157, FrameBench Cases 50 of 50, a new Case checks a reused chunk is zeroed past its used rows, full CI green so Snapshot, hash, Recording and Equivalence Harness Cases pass with no re-recording. Tried and reverted as inside the noise: a reference scan in the Command Buffer's descriptor-slot lookup, a manual loop instead of Array.Fill for Change Versions (listed in docs/engine/performance.md). Not verified or not attempted: the harness `stateHash` differs between two runs of the same build because it is taken after a time-dependent number of frames (determinism evidence is the Cases and CI); the one-entry add/remove edge cache is marginal (about 8 percent on the bare loop, nothing at frame level) and can be removed; bounds-check-free generated loops were not tried (bandwidth-bound); Snapshot and World-hash cost not profiled (no baseline scene exercises them). Follow-up: a replacement still costs about 185 ns; applying a Create and its Adds as one archetype move would remove most of it but changes how many Change Versions a replacement uses and therefore what a Recording of a `Changed` filter sees, so it needs its own decision.
