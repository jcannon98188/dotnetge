---
kind: ticket
title: "Input Service: game-facing input state, actions and bindings"
status: open
type: grilling
created: 2026-12-11
updated: 2026-12-11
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
