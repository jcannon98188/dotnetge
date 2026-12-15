---
kind: ticket
title: Mobile and console review of the settled design
status: resolved
type: grilling
blocked_by: [44, 45]
tags: [mobile, console]
created: 2026-12-15
updated: 2026-12-15T16:48:37Z
---

## Question

Review the settled design (ADRs 0001 to 0031) against mobile and console constraints and record what must change or be guarded now so those targets are not precluded. V1 builds and tests neither (map Notes); this ticket produces amendments and guard rails, not mobile code.

Questions to settle:
- Lifecycle: how suspend, resume, low memory and terminate reach the Game (the Input Batch lifecycle events of ADR 0016), and what the Frame, Snapshot and Storage Area contracts need for a platform that can kill the process at any suspend.
- SDL main callbacks for iOS and their effect on the launcher and ADR 0007's `Run(game)` model.
- GUI and input: on-screen keyboards and safe areas (ADR 0016, ADR 0026), touch focus for the GUI (ADR 0012), and the on-screen touch controls and touch Binding sources that ADR 0031 left open.
- Rendering: the ETC2 and ASTC Features and Requirements (ADR 0022), content baking for them (ADR 0023), a mobile start-up presenter, and whether a compat-style reduced WebGPU profile for Android GLES 3.1 would be wanted (ADR 0008 treats it as a mobile-review item, not a V1 fallback).
- No-JIT and trimming: re-check the NativeAOT-compatibility gate and the HMR scope (ADRs 0004, 0006, 0029) against iOS and console rules.
- Memory, thermal and power budgets for the fixed-step Game, and the browser-on-mobile assumptions of ADR 0006.
- Which settled ADRs need an amendment now, and which assumptions get a Merge Gate or Conformance Suite guard (ADRs 0020, 0027).

Out of scope: macOS and Metal (their own ticket), console vendor SDK specifics (not available to the project), and building any mobile or console support in V1.

Blocked by the mobile and console facts research ticket and by the macOS and Metal design ticket.

## Answer

Settled in a grilling session (19 questions, every recommendation accepted) and recorded in ADR 0033, with a short pointer bullet added to ADRs 0007, 0008, 0016, 0017, 0022, 0023, 0025, 0026, 0027, 0029 and 0031 and new glossary terms Suspending, Memory Warning and Thermal State (Surface and Audio Lock amended). ADR 0004 and HMR scope are unchanged.

**Lifecycle.** Append-only `Suspending` event (also for terminating) in one final Frame, the layer holds the OS grace period until that Frame's Storage Writes complete, then withholds Frames until `Resumed`; Storage Areas gain write completion events and atomic-replace writes; the Snapshot is never a save or kill-recovery format. `MemoryWarning` makes Services release only re-creatable caches (no asset eviction, ADR 0017 stands); `ThermalStateChanged` (four levels) triggers no engine action; a Platform Command requests a target presentation rate; a backgrounded mobile app is suspended, so hidden-keeps-Frames is desktop-only. Fixed Update catch-up is a configurable maximum per Frame with excess time dropped.

**Loop.** `Run` need not block or return, the Game thread is whichever thread the layer calls `Frame` on, mobile layers use SDL3 main callbacks and desktop keeps `SDL_MAIN_HANDLED`.

**Surface and GPU.** Surface gains `Orientation` and `PhysicalDpi`; the keyboard stays an inset change (the iOS layer translates the view shift); zero-size Surface while the OS surface is gone, platform surface and swapchain recreated by the Graphics Service, in-flight Frames drained in the final Frame; device loss stays fatal. No compat, GLES or reduced profile ever (Android is Vulkan 1.1+ meeting the Baseline, qualifying fraction unmeasured). Mobile start-up failures use the OS alert with the same Reason Codes; no engine splash.

**Content.** `TextureCompression` becomes an open set (BC, ASTC, ETC2, None), one block format per profile, no dual bake; `texture-compression-astc` and `-etc2` reserved as Feature names; encoder decided when mobile is built.

**Input and GUI.** Tap focuses and edits like a click; committed-text-only mobile input accepted; touch handles and magnifiers are GUI Renderer content later; on-screen controls are an optional GUI widget feeding Actions through the networking injection path (no Binding grammar change); Gesture thresholds derive from `PhysicalDpi`.

**Net and audio.** No new networking mechanism (timeout, full-state rejoin, Prediction ring discarded, tick clock resynced); pause-all audio command in the final Frame; Audio Lock widened to any platform-denied output.

**Runtimes, build and guards.** No engine hot path may depend on the JIT or a fast interpreter; banned-API list gains DynamicMethod, GetDelegateForFunctionPointer, NativeLibrary.Load outside Platform Layers and AssemblyLoadContext outside the dev launcher; hosted arm64 Linux Merge Gate lane (headless suites on CoreCLR and NativeAOT plus NativeAOT publish); mobile Launchers built outside the Merge Gate (iOS needs a Mac), no iOS or Android runtime identifiers or native packs in V1; compiler backend seam stays closed; iOS browsers unsupported and Chrome Android best-effort; Apple 2.5.2, Play 16 KB pages and 500 MB limit recorded as constraints. Device-free guards: Platform Layer Cases (final Frame, storage completion, zero-size Surface, Frames withheld), a callback-driven stub layer in the out-of-tree sample, an ASTC-no-BC fake-adapter Case, a suspend-beyond-timeout networking Case, an audio pause-all Case and a catch-up cap invariant.
