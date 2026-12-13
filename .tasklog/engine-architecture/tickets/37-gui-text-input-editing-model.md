---
kind: ticket
title: GUI text input editing model
status: open
type: grilling
blocked_by: [27]
created: 2026-12-11
updated: 2026-12-11
---

## Question

Decide how editable text works in the GUI, given the full-script text stack (ADRs 0012 and 0015) and the input contracts the Platform Layer interface settles.

Questions to settle:
- Bidi-aware caret movement and selection, grapheme-correct editing, and word and line navigation.
- Layout mirroring for right-to-left locales.
- IME interplay with Text Layout: composition display, candidate-window placement from the caret rectangle, and what the Input Batch carries.
- Clipboard, undo and the on-screen-keyboard interplay as far as the Platform Layer interface exposes them.
- How the editing model is tested against the text conformance suites.

## Comments

From ADR 0018: stored text values are immutable and an edit commits a new value and writes a new Text Handle, so the text input's live editing buffer may be a mutable structure outside the Text Store that commits new values. How often it commits (per keystroke or on composition end) and where the buffer lives are for this ticket to decide.
