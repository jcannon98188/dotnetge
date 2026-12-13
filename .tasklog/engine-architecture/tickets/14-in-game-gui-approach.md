---
kind: ticket
title: In-game GUI approach
status: resolved
type: grilling
blocked_by: [9, 10]
created: 2026-12-11
updated: 2026-12-11T05:54:57Z
---

## Question

What is the in-game GUI solution? Decide immediate-mode vs retained-mode (or both layers), whether it is ECS-native, how it renders on the RHI, layout and text (fonts, shaping, IME, localisation), input routing relative to game input, and whether it also serves dev tooling/debug overlays.

## Answer

**Decision: ADR 0012.** An own-built, two-layer GUI on a shared foundation.

- **Layers (Q1, Q2):** a retained-mode GUI for players plus a separate immediate-mode Debug UI for dev tooling. Both are written by us; no third-party GUI library (Dear ImGui is native; managed libraries rely on reflection or other renderers).
- **Text (Q3):** text is a shared foundation package used by the GUI, both Renderers and debug overlays. Technique is deferred to a research ticket (Managed text shaping and glyph rasterisation under AOT and Mono WASM) and a follow-up grilling ticket (Text and fonts: shaping, rasterisation, scripts and localisation).
- **Rendering (Q4):** the GUI Renderer is a third optional Renderer, screen-space and batched, drawing both layers from one command list after the 2D and 3D Renderers.
- **Input (Q5):** consume-based routing; UI marks events consumed in a per-Frame overlay, game input sees the rest, the Input Batch is immutable.
- **ECS (Q6):** GUI nodes are Entities with unmanaged Components and their own layout rectangle (not Transform); strings live in a per-World text store addressed by handle.
- **Layout (Q7):** flexbox-style subset with absolute and anchored positioning, incremental, no grid in V1.
- **Debug UI (Q8, Q19):** an injected immediate-mode Service, stripped from Release by default, with built-in dev panels; draws through the GUI Renderer, runs but draws nothing on null and headless Backends, hidden by default, consumes input only for its own panels, no Snapshot or replicated state.
- **Units (Q9):** logical units from display scale plus an optional author scale; physical-pixel rendering; no reference-resolution stretch.
- **Navigation (Q10):** first-class focus and directional navigation across pointer, touch, keyboard and gamepad.
- **Accessibility (Q11):** semantic role and name on nodes plus a focus-change Event; no assistive-technology bridge in V1.
- **Styling (Q12):** Style assets with state variants grouped into swappable Themes, per-node overrides, inheritance only for text properties.
- **Roots (Q13):** GUI root Entities name a Camera or the Surface with a draw order; several per World; no world-space GUI in V1.
- **Events (Q14):** interactions raise Events carrying the node's Entity handle and an author id; no callbacks or delegates.
- **Controls (Q15):** minimal built-in set (container, text, image, button, toggle, slider, progress bar, text input, scroll area); the rest is composition shipped as samples; a custom-draw Component takes author Shaders.
- **Transitions (Q16):** built-in tweens for style state, opacity, offset and scale; general animation left to its own decision.
- **Reload (Q17):** the text store is part of the Snapshot; no other GUI-specific reload machinery; Style assets, Themes and fonts reload behind stable handles; the Debug UI reflects code changes next Frame.
- **Text input (Q18):** the Input Batch carries text, composition and key events; the GUI owns the editing model and reports its caret rectangle and text-input-active state to the Platform Layer.

Follow-ups: asset formats for Style, Theme and GUI Scenes go to the asset pipeline; the Input Batch additions and the caret and text-input signals go to the Platform Layer interface. Vocabulary added to GLOSSARY.md (GUI, Debug UI, GUI Renderer, GUI Root, Theme, Focus, Input Consumption).
