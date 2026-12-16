---
kind: ticket
title: Dev launcher and HMR
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [7, 13]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T23:50:49Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0004, 0033).

**What to build:** The desktop dev launcher with whole-Game-Module reload in a collectible AssemblyLoadContext, Snapshot restore, and authored converters for changed Component layouts. The launcher is the only place `AssemblyLoadContext` is allowed.

**Acceptance criteria**
- [ ] Editing a System reloads the module and continues from the Snapshot at the same Frame.
- [ ] A same-module Reload at Frame N continues identically to an uninterrupted run (Equivalence Harness).
- [ ] The banned-API check allows `AssemblyLoadContext` only in the dev launcher.
