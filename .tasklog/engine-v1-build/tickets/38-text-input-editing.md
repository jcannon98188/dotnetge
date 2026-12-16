---
kind: ticket
title: Text input editing
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [34, 36]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T11:52:44Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0026, 0033).

**What to build:** The text edit model, Text Edit State, Composition (where the platform reports it), undo and clipboard; a tap focuses a text input and starts editing like a click.

**Acceptance criteria**
- [ ] Caret movement, selection and Backspace match headless Chromium `contenteditable` over the same baked fonts, apart from a justified allowlist (recorded outputs, drift-checked).
- [ ] Undo and redo behave per the edit model under random edit sequences.
