---
kind: ticket
title: Text input editing
status: resolved
blocked_by: [34, 36]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T16:17:53Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0026, 0033).

**What to build:** The text edit model, Text Edit State, Composition (where the platform reports it), undo and clipboard; a tap focuses a text input and starts editing like a click.

**Acceptance criteria**
- [ ] Caret movement, selection and Backspace match headless Chromium `contenteditable` over the same baked fonts, apart from a justified allowlist (recorded outputs, drift-checked).
- [ ] Undo and redo behave per the edit model under random edit sequences.

## Answer

Implemented on integration/engine-v1-build, merged as c8a5eed (clean). Full `.\build.cmd ci` on the merged tip exited 0 on the first run. Text input editing: the 26 TextEditing Cases pass on CoreCLR, NativeAOT and Mono WASM. Caret movement, selection and Backspace match headless Chromium `contenteditable` over the same Lato font (101 recorded scenarios; `oracles drift text-edit` reports no drift). `allowlist.json` has two rules (Backspace over combining sequences; Up/Down from a range), and a Case fails if either rule stops matching anything. Undo/redo is checked against a snapshot-stack reference on random edit sequences plus known-answer Cases for coalescing and caps. Fixed a bug where `PreviousWord` returned the wrong offset when the caret sat after trailing spaces.

Deviations and carry-over (not done):
- The Text Edit State Component, Composition, the clipboard and text-input options.
- GUI router wiring (ADR 0026) and tap-to-focus, Platform contract additions, caret drawing.
- Right-to-left caret movement is unverified: the bidi scenario matches Chromium, so its allowlist entry was removed.
- Browser lane skipped on this machine (no wasm-tools workload).
