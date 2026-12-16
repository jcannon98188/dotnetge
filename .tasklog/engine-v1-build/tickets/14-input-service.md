---
kind: ticket
title: Input Service
status: resolved
blocked_by: [6, 9]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T00:00:03Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0031, 0033).

**What to build:** The Input Service: the Input Phase, per-tick Input Snapshots, generated Actions and Action Maps, rebinding with Binding Overrides, Gestures (thresholds derived from `PhysicalDpi`), and rumble and pointer-lock Platform Commands.

**Acceptance criteria**
- [ ] Recordings of Input Batches drive Actions deterministically in a headless Game.
- [ ] Rebinding and Binding Overrides change Action results as specified.
- [ ] Gesture recognition scales with `PhysicalDpi`.
- [ ] Actions can also be injected through the same path networking uses.

## Answer

Merged into integration/engine-v1-build (598c7ff); build.cmd ci exit 0 (Input suite 73/73 on CoreCLR; AOT/WASM runs part of CI). Input Service: Input Batches drive Actions deterministically from Recordings; rebinding and Binding Overrides; gesture recognition scaled by PhysicalDpi (96 dpi fallback when unknown); Actions injectable via ActionStates.Inject and replayable from a Recording. Adopted the platform ticket's input definitions (Wheel = 13 in thousandths of a notch, DOM pointer-button numbering, key repeats ignored). Not done/unverified: Action State is not a declared-access World Resource and not in Snapshots/World hash; Action Map stack is per World not per player; InputSnapshot is managed (not blittable) with per-Frame lists; binding documents validated at Game registration not build time; no networking input message, no on-screen touch controls; rumble and pointer lock dropped during prediction re-run (untested); Desktop and Browser layers do not yet emit gamepad, touch, pointer-delta and pointer-lock events, so real-platform and mobile behaviour (gamepad numbering, touch) is unverified; Linux not run.
