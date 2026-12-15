---
kind: ticket
title: GUI layout engine
status: resolved
blocked_by: [3]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T18:36:03Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0012, 0020).

**What to build:** A flexbox layout engine whose supported properties behave identically to CSS.

**Acceptance criteria**
- [ ] Layout results match headless Chromium over a corpus seeded from Yoga's fixtures, apart from a short justified deviation list.
- [ ] A property is supported only where it behaves as in CSS.
- [ ] Runs on CoreCLR, NativeAOT and Mono WASM using recorded outputs.

## Answer

Merged into integration/engine-v1-build (27fce2f). Flexbox layout engine (LayoutTree/LayoutStyle, incremental layout, ILayoutMeasure hook) in src/Gui/Layout; 40 GuiLayout Cases on CoreCLR/NativeAOT/WASM, 24 differential against recorded Chromium output (chrome-headless-shell 159) for Yoga v3.2.2 fixtures, matching within 0.05 px. 22 text-root fixtures skipped until the text stack supplies measures; flex-basis:content unsupported. Linux Chromium hashes and nightly drift not exercised.
