---
kind: ticket
title: GUI text input editing model
status: resolved
type: grilling
blocked_by: [27]
created: 2026-12-11
updated: 2026-12-13T19:15:00Z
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

From the text assets decision (ADR 0024): text input works on literal text values only (a localised reference is not editable in place); spans carry a 32-bit link tag that the GUI must report in hit-test and click Events, and editing a literal's spans (offsets are UTF-16 code units, snapped to grapheme clusters) belongs to the edit model decided here. The Locale (BCP 47 tag) is available as the shaper's language for the text being edited.

## Answer

Decided in ADR 0026 (glossary: Caret, Selection, Composition, Text Edit State).

- **Buffer and commit:** no mutable editing buffer. Every edit writes a new immutable stored value (`ValueChanged`; `TextCommitted` on Enter in single-line or on blur). A Composition commits once, as one edit, when it ends or Focus leaves. Caret (UTF-16 offset on a grapheme boundary plus affinity), selection anchor and scroll offset are an unmanaged Text Edit State Component; the composing string and the undo history are transient GUI Service state (not Snapshotted, not replicated, capped, dropped on Reload, restore or destroy). A non-editor write to the focused input cancels the Composition, clamps the caret, clears selection and history, and sets a reset-composition flag on the Command.
- **Caret and navigation:** visual Left and Right, logical Delete and Backspace over whole grapheme clusters, a contiguous logical selection drawn as several rectangles, ligature-internal stops only where the font has ligature carets. UAX #29 word boundaries join the text package (`WordBreakTest` oracle); no dictionary segmentation in V1. Home and End use the visual line; Up and Down keep a remembered x.
- **Direction:** inherited `direction` (`ltr`, `rtl`, `auto`; Locale-derived default); flexbox mirrors exactly as CSS, so the Chromium Oracle covers it; images mirror only by an opt-in Style flag; a text input's `auto` is opt-in.
- **IME:** Composition event carries the composing string and an optional inner selection; the OS draws the candidate window from the caret rectangle in physical Surface pixels; no clause styling and no in-engine candidate UI in V1; an empty event cancels; Focus loss commits.
- **Platform contract (append-only, ADR 0016):** hints field (single or multi-line, content type) and reset flag on the text-input Command; plain-text clipboard Commands with asynchronous answers and a denied event; click count on pointer-down; primary-modifier flag in Platform Info. Shortcuts come from a replaceable keymap.
- **Undo:** managed per-Entity history of plain copies, coalesced by edit kind and layer-clock time, one entry per IME commit.
- **Control and spans:** single and multi-line, read-only, password, placeholder, maximum length in grapheme clusters (default 64K code units, `InputRejected` Event), built-in character filter, no callbacks. Typed text inherits the previous grapheme's Span attributes, link tags do not grow at their edge, and editable text never reports link tags on a press.
- **Interaction:** click, drag, shift-click, double-click word, triple-click paragraph with platform click counts; touch is a click in V1; each input is its own scroll viewport that keeps the caret in view; keyboard and pointer Focus start editing at once, gamepad Focus needs an activate press.
- **Scope:** names, chat, search, forms and notes up to tens of kilobytes, paragraph-granular layout; code and long-document editing are not V1 goals.
- **Testing:** headless Cases on the virtual clock, `WordBreakTest` and `BidiCharacterTest` as exact oracles, headless Chromium `contenteditable` as a differential Oracle for caret and selection with a justified allowlist, and Recordings for IME.

ADRs 0012, 0015, 0016, 0018 and 0020 are amended with append-only consequences.
