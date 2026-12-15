---
kind: ticket
title: Systems and deterministic scheduler
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [4]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T17:57:28Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0002, 0003, 0020).

**What to build:** Generated attributed-method Systems with declared component access, the Phases, and a parallel scheduler that is provably equivalent to a serial run. Includes the first Equivalence Harness (serial against parallel).

**Acceptance criteria**
- [ ] Declared access conflicts are detected at build time with named diagnostics.
- [ ] The Equivalence Harness shows identical World bytes under serial and parallel scheduling for random Systems and scenarios.
- [ ] Generated System code has golden generated-source tests.
- [ ] Runs on CoreCLR, NativeAOT and Mono WASM.
