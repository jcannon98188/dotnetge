---
kind: ticket
title: BC texture baking
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [11]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T23:02:34Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0023, 0033).

**What to build:** A managed BC texture encoder in the bake, with `TextureCompression` as an open set (BC, ASTC, ETC2, None) and exactly one block format per Target Profile (no dual bake). ASTC and ETC2 encoders are deferred.

**Acceptance criteria**
- [ ] BC output is byte-identical across re-bakes and decodes within a named PSNR/error tolerance of the source.
- [ ] A Target Profile selecting an unimplemented format fails the bake with a named diagnostic.
