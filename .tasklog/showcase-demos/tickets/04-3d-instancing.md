---
kind: ticket
title: 3D instancing
status: claimed
claimed_by: implementer-04
blocked_by: [3]
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-17T23:36:45Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` tickets 24 and 43.

**What to build:** The Mesh Renderer issues a draw per mesh instance. Add instanced drawing: batch instances sharing a mesh and Material into one draw with a per-instance data buffer, across the RHI and all three Backends, including the shadow pass.

**Acceptance criteria**
- [ ] The RHI exposes instanced indexed draws; every Backend implements them with a result test.
- [ ] The Mesh Renderer batches identical mesh and Material instances, including in the shadow pass, and falls back to single draws where batching is impossible.
- [ ] Image goldens for a 10,000-instance scene match between batched and unbatched rendering within the recorded tolerance.
- [ ] Draw-call count for the scene is asserted in a Case, so a batching regression fails.
