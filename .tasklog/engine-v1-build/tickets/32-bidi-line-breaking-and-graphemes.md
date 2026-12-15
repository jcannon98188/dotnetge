---
kind: ticket
title: Bidi, line breaking and graphemes
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [3]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T17:52:20Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0018, 0020, 0026).

**What to build:** Unicode bidirectional algorithm, line breaking and grapheme and word segmentation in managed code.

**Acceptance criteria**
- [ ] Exact pass on the Unicode conformance files (including `BidiCharacterTest` and `WordBreakTest`).
- [ ] Suite runs on CoreCLR, NativeAOT and Mono WASM.
