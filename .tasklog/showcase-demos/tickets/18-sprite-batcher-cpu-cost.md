---
kind: ticket
title: Sprite batcher CPU cost
status: resolved
blocked_by: [11]
tags: [ready-for-agent, perf]
created: 2026-12-18
updated: 2026-12-18T07:44:48Z
---

## Question

Parent spec: `showcase-demos/spec`; follows ticket 11 (renderer performance pass) and the baseline in `docs/engine/performance.md`.

**Problem:** After ticket 11 the `sprites` scene still takes a median 7.3 ms at 50,000 sprites (about 146 ns per sprite) and 1.18 ms at 10,000, on both Vulkan and Direct3D 12. The frame split in `docs/engine/performance.md` shows the scene is CPU-bound in `SpriteBatcher` (`src/Renderer2D/SpriteBatching.cs`) and its callers: the gather of candidates from the World (`SpriteSystems`), the cull, the sort, and the copy of the quads into the instance buffer. A mature batched 2D renderer spends tens of nanoseconds per sprite, so there is room. Ticket 11 changed the comparer, the cull and a copy and gained only about 13 percent.

**What to build:** Split the sprite frame into its parts (gather, cull, sort, emit, upload, record, wait), record the split for 10,000 and 50,000 sprites with the load stated, then attack the largest parts in order. Candidates to consider, only where the split supports them: one packed 64-bit sort key per sprite with a radix or key sort, and no sort at all when the sprites are already in order (cheap to test while building the keys); a smaller instance record (`SpriteInstance` today carries a full 4x4 `Model`, 112 bytes per sprite, where a 2D sprite needs a 2D affine transform and a depth); a cheaper cull for sprites without rotation, or a vectorised cull; building the instances in parallel over ranges of the sorted keys; and keeping the instances of sprites that did not change between frames (static sprites) instead of rebuilding them. Keep the drawing order, the cull results and the pixels identical: the sort contract in the `SpriteBatcher` summary (sort layer, then depth farther first, then Entity order) must hold, and Image goldens and Recordings must not change except for a recorded reason. A change that cannot be shown to beat the noise is not kept.

**Target (an aim, reported honestly):** 50,000 sprites at or under 3 ms median on both Backends on this machine, and 10,000 at or under 0.6 ms. If a target is not met, say which and why.

**Acceptance criteria**
- [ ] The per-part split for 10,000 and 50,000 sprites is recorded in `docs/engine/performance.md` with the load stated, before any change.
- [ ] Every change cites the part it targets and reports before and after with the spread of alternating rounds, as in the ticket 11 section.
- [ ] The drawing order, culling and pixels are unchanged: the existing sprite Cases, Image goldens and Recordings pass, with new Cases for any new ordering edge (equal depth, many sprites on one layer, sprites already sorted, sprites in reverse order).
- [ ] The sprite scene still allocates no more per frame than its budget in `eng/frame-bench.json`, and the budget is tightened where the number allows.
- [ ] `eng/frame-baseline.json` is re-recorded for the sprite rows only, as its own commit with the reason.
- [ ] The result is compared with the targets above and the ticket states honestly which target was met and which was not.

## Follow-ups

12-bit radix digits to save a pass; a 96-byte `SpriteInstance` (changes all three Backends and the Command Stream at once because shaders ship precompiled); parallel cull or avoiding the staging copy; the upload is the RHI's `WriteBuffer` cost. The D3D12 fence-pacing test is timing-dependent and should be made deterministic.

## Answer

Done on branch `worktree-agent-a439428e1652685a0` (head 64285d1), merged to `integration/showcase-demos`. Full CI exit 0 on that commit. All timings were taken on a loaded shared machine, in five alternating rounds; a figure is the median of the rounds' medians.

Frame median before to after:
- 10,000 sprites: Vulkan 1.189 to 0.569 ms, Direct3D 12 1.196 to 0.533 ms (aim 0.6 ms: met on both).
- 50,000 sprites: Vulkan 7.460 to 3.446 ms, Direct3D 12 7.386 to 3.547 ms (aim 3 ms: not met). A later run on a quieter machine gave about 3.07 to 3.16 ms and every round's median was still above 3 ms; the miss is about 2 to 6 percent on a quiet machine and 15 to 18 percent on a busy one.

Changes kept (each with its target part and before/after in `docs/engine/performance.md`): a radix sort on a packed key (ADR 0043), quads staged and copied once with batches as an open run, and a cull cache with a `Vector128` test. Three attempts were not beyond noise and are not in the code. The per-part split (cull, sort, emit, upload, record; gather shown beside it, wait and submit quoted) was recorded before any change.

Behaviour: drawing order, culling and pixels unchanged; no golden, Recording or tolerance changed. New Cases cover equal depth, many sprites on one layer, already-sorted and reverse input, every sort size up to 70,000, batch splits, not-a-number depth and the cull against a corner-by-corner test. A mutation check (the sort wrongly believing Entities ascend) failed 5 Cases. The not-a-number and allocation Cases also pass on the old batcher, so they are guards and not failing-first tests. The Vulkan sprite budget went from 4,096 to 3,072 B (the scene allocates 1,992.5 B a frame) and a new Case holds a steady-state build to zero bytes. Sprite rows of `eng/frame-baseline.json` re-recorded as their own commit (5bc678c) after the merge with ticket 16 changed the Direct3D 12 rows.

On the way: the first CI run failed on one Case because a page-number `Dictionary` keyed on a struct allocated 112 B per distinct image on Mono WebAssembly; replaced with a scan, timings unchanged. The second CI run failed the D3D12 test `Waiting_for_a_Frame_the_GPU_has_not_finished_blocks_on_the_fence...`, which needs the GPU to be slower than the spin loop, so a fast GPU can leave its counter at 0; it passed 6 of 6 alone and in the first run, D3D12 was not touched, and the final CI passed it. That it is a pre-existing flake is inferred, not shown.

Not verified: browser WebGPU replay cost and GPU time (no harness path); the final code's headline numbers come from pre-merge builds, after the merge only the baseline rows were re-measured and a second run agreed within 3 percent; Vulkan at 2,000 sprites is noisy in the baseline (spread 51 to 122 percent).
