---
kind: ticket
title: Sprite batcher CPU cost
status: claimed
claimed_by: implementer-18
blocked_by: [11]
tags: [ready-for-agent, perf]
created: 2026-12-18
updated: 2026-12-18T04:54:56Z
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
