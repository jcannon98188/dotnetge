---
kind: ticket
title: Scenes
status: open
blocked_by: [5, 11]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0017, 0021).

**What to build:** The Scene text syntax, baking after the C# compile, spawning through the Command Buffer, nested Scene overrides, and server-only Network Ids.

**Acceptance criteria**
- [ ] A Scene bakes and spawns the expected Entities and Components in a headless Game.
- [ ] Nested overrides apply as specified.
- [ ] A Scene referencing a missing Component type fails the bake with a named diagnostic.
- [ ] Scene bake is byte-identical across re-bakes.
