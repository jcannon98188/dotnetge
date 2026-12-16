---
kind: ticket
title: Asset and shader reload
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [11, 18, 51]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T04:55:34Z
---

## Question

Parent spec: `engine-architecture/spec` (ADR 0004).

**What to build:** Independent reload of assets and shaders in the dev launcher behind stable handles, without reloading the Game Module.

**Acceptance criteria**
- [ ] Changing a texture or shader source updates the running Game and handles stay valid.
- [ ] A shader compile error is reported and the previous shader stays active.
