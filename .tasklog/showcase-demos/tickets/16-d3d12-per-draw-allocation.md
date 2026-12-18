---
kind: ticket
title: D3D12 per-draw allocation
status: resolved
blocked_by: [11]
tags: [ready-for-agent, perf]
created: 2026-12-18
updated: 2026-12-18T06:39:33Z
---

## Question

Parent spec: `showcase-demos/spec`; follows the baseline in `docs/engine/performance.md` and the renderer pass in ticket 11.

**Problem:** The `meshes` scene on Direct3D 12 allocates about 215 B per draw: 107 KB per frame at 500 instances, 419 KB at 2,000 and 1.7 MB at 8,000. At 8,000 it runs 104/100/100 generation 0/1/2 collections in 300 frames. The same scene on Vulkan allocates a flat 2 KB per frame, so allocating per draw is not required. The allocation budget for this scene in `eng/frame-bench.json` records what the engine does today and is the thing to tighten.

**What to build:** Find where the D3D12 backend (`src/Rhi.D3D12`, `src/Bindings.D3D12`) allocates per draw and per frame: managed arrays, boxed structs, delegates, descriptor or root-argument setup, COM wrapper objects. Profile first (allocation sampling on the real GPU), then remove the allocations with pooled, stack-allocated or cached storage. Do not change the Vulkan backend or the public RHI surface unless a change is needed and justified in an ADR.

**Acceptance criteria**
- [ ] The cause is named, with the allocation profile that shows it, before any change.
- [ ] The D3D12 `meshes` scene allocates no more than the Vulkan scene at the same count, or the remaining allocation is explained, and the budget in `eng/frame-bench.json` is tightened to match with its reason.
- [ ] The D3D12 `sprites` and `particles` scenes are re-measured, and their budgets are tightened where the number allows.
- [ ] Generation 1 and generation 2 collections are zero for all three D3D12 scenes at every count, or the exception is stated.
- [ ] Image goldens and Recordings are unchanged, or each re-record has a recorded reason.
- [ ] Before and after frame times are reported with noise quantified, taken under stated load.

## Follow-ups

The remaining 1.1 to 2.1 KB a frame comes from the Graphics Service and the RHI binding state, on Vulkan too; pooling that is a follow-up.

## Answer

Done on branch `worktree-agent-aece3a5b921398c1e` (head 46af48c), merged to `integration/showcase-demos`. Full CI exit 0 on that commit (the first run failed once on ticket 11's `FencePacingTests` assertion; it passed 6 of 6 in isolation and in the full rerun with no code change, attributed but not proven to CPU load).

- Cause (from the new `DOTNETGE_FRAME_ALLOC=1` sampled profile and a copy-command test): `Cmd[]`, the array behind each encoder's `List<Cmd>`, was a new list every Frame grown by doubling (about 284 B per command, in large-object-heap arrays); a pile of per-frame objects (translator, Frame record, bind-group objects, barrier lists, queued-write objects, clear-colour arrays); and LINQ in bind-group and bind-group-layout creation. On this tip the meshes scene was already flat at 7.5 KB a frame at 500, 2,000 and 8,000 instances because ticket 11's instancing means few commands, but the per-command growth was still in the Backend.
- Fix (ADR 0042): rent command storage from a pool and keep the translator, Frame record and bookkeeping across Frames. No public API added; Vulkan Backend and public RHI surface untouched.
- Allocation per frame on D3D12, before to after (6,000 frames, profiler off): meshes 7,497 to 1,920 B (Vulkan about 3.0 KB in the same sitting); sprites 4,304 to 1,160 B; particles 8,321 to 2,080 B (Vulkan 3,264 B). Budgets tightened: meshes 3 KiB with the per-entity term removed, sprites 6 to 2 KiB, particles 10 to 3 KiB. D3D12 rows of `eng/frame-baseline.json` re-recorded.
- Collections: 0/0/0 in the lane's 300-frame runs for all three scenes at every count. A 6,000-frame run can show one generation 1 collection from the roughly 2 KB a frame that the layers above the Backend still allocate (Vulkan does the same).
- Test that fails without the change: `FrameAllocationTests` in `tests/DotNetGE.Rhi.D3D12.Tests` (old Backend: 1,704,921 B a Frame against 2,448 B for 8 commands, plus 100 gen1 and 100 gen2 collections in 200 Frames; new: passes).
- Frame times: four alternated runs of each build, 3 repeats of 6,000 frames, on a shared machine; the ranges of the medians overlap in every case, so no frame-time change is claimed. A separate mean-frame measurement is also no slower. Goldens and Recordings unchanged.

Not verified: particles p95/p99 looked worse after in the first alternated runs, but in alternation both builds and Vulkan showed the same tail and the lane's own runs were mixed (p95 0.63, 0.06, 0.06 ms in three consecutive runs); cause not isolated, it looks like the sitting. The memory the pooled blocks hold was not measured. `change guards` and `contract` were not run because no public surface changed.
