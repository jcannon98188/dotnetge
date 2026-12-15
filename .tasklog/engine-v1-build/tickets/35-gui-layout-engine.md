---
kind: ticket
title: GUI layout engine
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [3]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T17:52:21Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0012, 0020).

**What to build:** A flexbox layout engine whose supported properties behave identically to CSS.

**Acceptance criteria**
- [ ] Layout results match headless Chromium over a corpus seeded from Yoga's fixtures, apart from a short justified deviation list.
- [ ] A property is supported only where it behaves as in CSS.
- [ ] Runs on CoreCLR, NativeAOT and Mono WASM using recorded outputs.
