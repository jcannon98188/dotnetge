---
kind: ticket
title: Retained GUI
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [14, 21, 33, 35]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T07:10:17Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0012, 0031, 0033). Large ticket; split by node model / input routing / renderer if it overflows a context window.

**What to build:** The ECS-native retained GUI: nodes as Entities, Style and Theme assets, Events, consume-based input routing, focus navigation, and the GUI Renderer.

**Acceptance criteria**
- [ ] A GUI scene lays out and renders; image tests match goldens on software adapters.
- [ ] Recordings drive focus navigation and input consumption deterministically.
- [ ] GUI nodes survive Snapshot restore.
