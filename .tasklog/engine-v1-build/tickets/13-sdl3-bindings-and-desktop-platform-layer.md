---
kind: ticket
title: SDL3 bindings and desktop Platform Layer
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [10]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T19:34:39Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0007, 0016, 0033).

**What to build:** The SDL3 binding generator with committed output and a drift check, per-RID SDL3 native packs, and the desktop Platform Layer: a real window with Surface (size, display scale, orientation, physical DPI), Input Batch, Storage Areas and the lifecycle events.

**Acceptance criteria**
- [ ] The desktop layer passes the Platform Layer Conformance Suite.
- [ ] Regenerating bindings with no input change produces no diff; drift fails CI.
- [ ] A real window opens, reports its Surface and delivers input on x64 Windows and Linux.
