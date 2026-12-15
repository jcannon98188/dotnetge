---
kind: ticket
title: "Input Service: game-facing input state, actions and bindings"
status: resolved
type: grilling
created: 2026-12-11
updated: 2026-12-15T04:21:57Z
---

## Question

Decide how the Input Service turns the Frame's Input Batch (ADR 0016) into what Systems use: the game-facing input state and the action layer on top of it.

Questions to settle:
- How Fixed Updates within one Frame see input: which Fixed Update gets a press or release edge, level state, and per-event timestamps, so simulation stays independent of display rate (ADR 0001) and replay-identical (ADR 0016).
- Action mapping and rebinding: named actions and axes bound to scancodes, logical keys, pointer buttons and gamepad inputs, contexts or maps, rebinding at runtime, and how bindings are stored (Storage Area) without reflection.
- Gesture recognition above the Platform Layer (double-click, long-press, drag, pinch) and where it lives.
- Gamepad player assignment, hot-plug and disconnect handling, and multiple local players.
- The Input Consumption overlay (ADR 0012): how the Input Service applies it to state and actions, and how consumption interacts with Fixed Updates.
- How a System declares and reads input (Service injection, generated access), and how a test or the headless layer drives it.

Out of scope here: the Platform Layer's event set and Platform Commands (decided in ADR 0016), the text editing model of GUI text inputs (their own ticket), and the browser message protocol.

## Comments

From the GUI text input decision (ADR 0026): the Input Service must not own text editing shortcuts. The GUI's replaceable keymap and its own consume-based routing handle them, keyed on the new primary-modifier flag in Platform Info. Pointer-down records now carry a platform-reported click count, so gesture recognition should use it instead of timing clicks, and a Composition or clipboard answer is an Input Batch event the GUI consumes while text input is active.

From the repo layout decision (ADR 0029): the Input Service lives in `Core` (not a separate package), so its public types are part of the `Core` assembly and the Platform Layer SPI types it consumes. Only its internals and public shape remain to decide here.

## Answer

Decided in ADR 0031 (vocabulary in GLOSSARY.md: Input Snapshot, Local Player, Action, Action Map, Action State, Binding, Binding Overrides, Gesture).

- **Phase and Fixed Updates.** A new `Input` Phase runs once per Frame before the Fixed Updates: ingest, GUI and Debug UI routing (previous Frame's layout), gesture recognition. The Input Service splits the unconsumed events across the Frame's Fixed Updates by timestamp into immutable per-tick Input Snapshots, carries newer events and zero-Fixed-Update Frames to the next Frame, and gives the Variable Update a per-Frame snapshot; one snapshot type and query API, view chosen by Phase.
- **Consumption.** Applied once in the Input Phase: a consumed press hides its release from the game; a release is never consumed for a control the game holds; pointer motion is consumed only during GUI capture (`PointerOverGui` flag otherwise). Focus loss, suspend and gamepad disconnect synthesise flagged releases; held controls stay neutral after refocus until re-pressed.
- **Actions.** Declared in C# by attribute on a partial static class, grouped into Action Maps, generated typed handles and a blittable Action State struct; kinds are button, axis and 2D axis. Default Bindings are a `.bindings` asset (ADR 0023 syntax) checked at build time. Binding sources: physical scancode by default, opt-in logical key, pointer buttons, wheel, pointer delta, standard gamepad; composites, chords and deadzone, scale, invert and normalise processors only; no custom processors or interactions in V1; last-used device recorded per player.
- **Players and state.** The engine owns Local Player slots (join, reclaim on reconnect; join UX is the game's). Each World that registers the Actions gets a per-World Action State Resource with an entry per Local Player and its own Action Map stack (exclusive maps; changes applied at next tick start). Fixed Update Systems read the tick's values, Update Systems the Frame's. Networking owns the built-in per-tick input message and writes remote players' state into the same Resource; Core knows nothing of networking.
- **Rebinding and output.** Binding Overrides document in the user-data Storage Area, capture via `BeginRebind` with `RebindCaptured` and `RebindCancelled` Events (conflicts reported, not resolved). Gestures are built-in `Core` recogniser Systems emitting Events (platform click count, no recogniser SPI). `Rumble` and pointer lock are player-addressed Platform Commands; rumble is cosmetic and dropped during Prediction re-runs.
- **Testing.** Scripted batches, direct Action State writes and Recordings, plus seeded random-batch invariants as the conformance suite (ADR 0020).
- ADRs 0001, 0012 and 0016 amended.
