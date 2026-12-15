---
kind: ticket
title: Content Packs, bake and async loader
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [6]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T18:44:42Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0017, 0023, 0033).

**What to build:** Asset Ids and typed asset references, the read-only Content Area, baking of Content Packs per Target Profile, and the budgeted asynchronous loader with refcounted Asset Sets.

**Acceptance criteria**
- [ ] Re-baking the same inputs is byte-identical.
- [ ] Bake-then-load round trips preserve content.
- [ ] Asset Sets match a naive reference model under random load/unload sequences.
- [ ] A wrong asset type is a compile error and references survive rebuilds.
- [ ] No automatic eviction occurs under a `MemoryWarning`.
