---
kind: ticket
title: Systems and deterministic scheduler
status: resolved
blocked_by: [4]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T18:16:37Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0002, 0003, 0020).

**What to build:** Generated attributed-method Systems with declared component access, the Phases, and a parallel scheduler that is provably equivalent to a serial run. Includes the first Equivalence Harness (serial against parallel).

**Acceptance criteria**
- [ ] Declared access conflicts are detected at build time with named diagnostics.
- [ ] The Equivalence Harness shows identical World bytes under serial and parallel scheduling for random Systems and scenarios.
- [ ] Generated System code has golden generated-source tests.
- [ ] Runs on CoreCLR, NativeAOT and Mono WASM.

## Answer

Merged into integration/engine-v1-build (a8a5ab5). System generator with declared access and DNGECO010-019 diagnostics, deterministic scheduler with serial/shuffled/parallel executors, Equivalence Harness comparing World bytes, golden generator tests; 69 Core Cases on CoreCLR/NativeAOT/WASM. Deferred: Services, Resources, Events, Change Versions (ADR 0013). Queries use per-entity ref/in parameters with With/Without attributes. ParallelExecutor runs by dependency-depth waves.
