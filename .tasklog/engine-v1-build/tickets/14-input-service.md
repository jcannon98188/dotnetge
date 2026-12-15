---
kind: ticket
title: Input Service
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [6, 9]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T22:41:01Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0031, 0033).

**What to build:** The Input Service: the Input Phase, per-tick Input Snapshots, generated Actions and Action Maps, rebinding with Binding Overrides, Gestures (thresholds derived from `PhysicalDpi`), and rumble and pointer-lock Platform Commands.

**Acceptance criteria**
- [ ] Recordings of Input Batches drive Actions deterministically in a headless Game.
- [ ] Rebinding and Binding Overrides change Action results as specified.
- [ ] Gesture recognition scales with `PhysicalDpi`.
- [ ] Actions can also be injected through the same path networking uses.
