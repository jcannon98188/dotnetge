---
kind: ticket
title: Glyph Atlases and text rendering
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [7, 20, 30, 32]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T05:37:12Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0018, 0020, 0033). Large ticket; split by rasteriser / atlas / layout Service if it overflows a context window.

**What to build:** On-demand bitmap and MTSDF Glyph Atlases, the cached text layout Service and text rendering. Atlas page release is the only action taken under a `MemoryWarning`.

**Acceptance criteria**
- [ ] Glyph rasters stay within ratcheting tolerances of FreeType rasters.
- [ ] Text image tests match goldens on software adapters.
- [ ] The layout Service cache is covered by reference-model tests.
