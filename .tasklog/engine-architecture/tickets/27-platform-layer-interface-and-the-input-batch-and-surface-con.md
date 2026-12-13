---
kind: ticket
title: Platform Layer interface and the Input Batch and Surface contracts
status: resolved
type: grilling
created: 2026-12-11
updated: 2026-12-11T23:33:53Z
---

## Question

Decide the interface every Platform Layer implements for the Game, and the data contracts it exchanges, so the SDL3 desktop layer, the browser layer and the headless layer are interchangeable (ADRs 0001, 0006, 0007).

Questions to settle:
- Lifecycle: start-up, requesting Frames, suspend and resume, visibility, resize and display-scale changes, quit, and who owns the loop on each layer.
- The Input Batch: the platform-neutral event set (keys and scancodes, text, IME composition, pointer, touch, wheel, gamepad, pointer lock and capture), timestamps, ordering and per-Frame delivery, including the text, composition and key events the GUI needs (ADR 0012). The spike on the worker-hosted browser design settled that input is posted at event time, not per animation frame (ADR 0006).
- The Surface description: size, display scale, how a resize reaches the Graphics Service, how a Surface is created per Backend.
- Signals back out: cursor shape and visibility, clipboard, fullscreen, window title, the caret rectangle and text-input-active signal the GUI sends, and storage paths for saves and caches.
- Which parts live in core and which per layer, the threading rules (the browser Game runs in a worker, ADR 0006), and whether the interface is a public SPI for out-of-tree layers (console, mobile) and how stable it is.
- How the headless layer satisfies it natively-free, and how a test drives it.

Out of scope here: the browser message protocol and the packed RHI command stream (their own ticket), Requirements declaration and start-up failure (their own ticket), audio.

## Answer

Decided with the user (grilling session, two rounds, all recommendations accepted). Vocabulary is in GLOSSARY.md (Frame Request, Platform Command, Platform Info, Storage Area added; Input Batch widened to include lifecycle events); the core call is ADR 0016.

1. **Shape:** the layer owns the loop and the contract is data in per Frame (Frame Request: monotonic timestamp from the layer's clock, current Surface description, lifecycle state; plus the Input Batch) and recorded Platform Commands out, applied by the layer after the Frame. No synchronous platform calls from Systems; non-instant results return as events.
2. **Time and determinism:** the Game never reads a clock or the environment; deltas and clamping derive from the Frame Request timestamp. Pacing belongs to the layer (desktop vsync-paced pump, browser requestAnimationFrame, headless manual or real-time). Recorded Frame Requests and Input Batches replay identically headless.
3. **Lifecycle:** FocusChanged, VisibilityChanged, Suspended, Resumed, QuitRequested are ordered events in the Input Batch. No Frames while suspended; hidden/minimised keeps Frames and skips the Render Phase if unpresentable; no engine auto-pause. QuitRequested is answered by a Quit command (default engine System unless the game installs a handler); browser has no veto, only best-effort pagehide. Start-up: layer creates window and Surface, constructs Game, Initialize, LoadAsync pumped by Frames, first real Frame waits.
4. **Surface:** a plain value: kind with native handles (Win32, Xlib, Wayland, Browser canvas, None), physical size, display scale, refresh-rate hint, safe-area insets, generation number. Created Backend-independently; each Backend builds its presentation target from the handles. One Surface per Game in V1.
5. **Surface change delivery:** current description in every Frame Request; Graphics Service compares generations and recreates its swapchain; zero size means no presentation; a SurfaceChanged Event lets Systems react.
6. **Keyboard and text:** KeyDown/KeyUp with physical scancode (our enum, USB HID/DOM code), logical key, modifiers, repeat flag, IsComposing flag; TextInput (committed UTF-16) and TextComposition (string plus caret offset, -1 unknown) only while text input is active.
7. **Pointer:** one family for mouse, touch and pen (down, up, move, cancel, enter, leave) with pointer id, kind, buttons, float physical-pixel position (top-left, Y down), pressure, optional tilt; wheel separate, normalised to notches with a precise flag; no mouse/touch synthesis; no gestures at this layer; no coalescing unless the batch cap is hit.
8. **Gamepad:** one standard layout (SDL3 mapping on desktop, W3C standard in browser); connect, disconnect, button, axis events; unmapped devices ignored in V1; rumble by Command; browser polls on the main thread per display frame; player assignment above the layer.
9. **Platform Commands (V1):** cursor shape (standard enum) and visibility; clipboard text (read answers with a ClipboardText event); borderless fullscreen toggle (FullscreenChanged event); window title; quit; gamepad rumble; SetTextInput(active, caret rect in physical pixels, kind hint); SetPointerMode(Normal|Locked) answered by PointerModeChanged. Unsupported commands are dropped, never errors. On-screen keyboard overlap is reported as a safe-area inset change.
10. **Pointer capture:** automatic in every layer; GUI logical capture is separate. Cursor confinement not in V1.
11. **Threading:** the Game is called from one thread only (main thread on desktop, worker in browser); only that thread writes the Input Batch and records Commands; scheduler workers never touch the layer.
12. **Input Batch representation:** one flat blittable buffer in arrival order, fixed-size event records (kind, layer-clock timestamp, payload union) plus a per-batch UTF-16 text arena; one batch per Frame, drained at Frame start; batch cap with move-coalescing fallback.
13. **Headless:** reference implementation, purely managed: virtual clock advanced only by Step, scripted input timeline in simulated time (including synthetic gamepads), settable Surface (kind None), recorded Commands, deterministic clipboard and fullscreen answers, in-memory storage, real-time mode for dedicated servers. The contract guarantees record-and-replay; whether the recorder ships in V1 is decided with the conformance suites ticket.
14. **Storage:** path-free async Storage Areas (user data, cache): System.IO on desktop, OPFS or IndexedDB in browser, memory headless. Packaged content loading is the asset pipeline's.
15. **Wiring and Platform Info:** launcher constructs layer and Game and calls layer.Run(game); the interface is small (Run, Storage, static Platform Info with capability flags such as can quit, fullscreen, pointer lock, touch, keyboard, rumble).
16. **Stability:** public SPI for out-of-tree layers, explicitly unstable in V1 like the Backend SPI, one interface version checked at start-up, append-only data types, unknown event kinds ignored.

**Design-for check (macOS, mobile, console):** the data-in/data-out contract and tick-driven Frame fit platforms that own the loop; safe-area insets, touch pointers, text-input kind hints and Suspended/Resumed cover mobile; the public SPI lets console layers live out of tree; nothing assumes a desktop window or a blocking loop.

**Surfaced:** a new Input Service ticket (game-facing input state, actions, bindings, gestures, player assignment) and fog for Platform Layer features beyond V1.
