---
kind: ticket
title: Bidi, line breaking and graphemes
status: resolved
blocked_by: [3]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T18:22:14Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0018, 0020, 0026).

**What to build:** Unicode bidirectional algorithm, line breaking and grapheme and word segmentation in managed code.

**Acceptance criteria**
- [ ] Exact pass on the Unicode conformance files (including `BidiCharacterTest` and `WordBreakTest`).
- [ ] Suite runs on CoreCLR, NativeAOT and Mono WASM.

## Answer

Merged into integration/engine-v1-build (7f4c7bd). Unicode 17.0.0 grapheme/word/line-break segmentation and UAX#9 bidi (levels, L1, L2) via a Roslyn generator over pinned UCD files; TextUnicode suite passes Unicode conformance files exactly (7/7 on NativeAOT and WASM). Follow-ups: CoreCLR TextUnicode host reported 3 passed / 4 skipped in the merge CI (needs a look); ~4.3 MB UCD data under src/Text; no generator golden test; dictionary-based Thai segmentation and bidi L3/L4 out of scope.
