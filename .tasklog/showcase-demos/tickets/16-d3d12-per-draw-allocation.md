---
kind: ticket
title: D3D12 per-draw allocation
status: claimed
claimed_by: implementer-16
blocked_by: [11]
tags: [ready-for-agent, perf]
created: 2026-12-18
updated: 2026-12-18T04:42:36Z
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
