---
kind: ticket
title: Components, World and Entities
status: resolved
blocked_by: [2]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T17:57:28Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0002 to 0004, 0020).

**What to build:** The ECS core: generated Component descriptors for unmanaged Components, archetype chunk storage, 64-bit generational Entity handles, the World, and Command Buffers for deferred structural changes.

**Acceptance criteria**
- [ ] Random operation sequences produce identical state in the ECS and a naive test-only reference model.
- [ ] Source generators have golden generated-source tests.
- [ ] The suite runs on CoreCLR, NativeAOT and Mono WASM.
- [ ] Stale Entity handles are detected, not aliased.

## Answer

Merged into integration/engine-v1-build (0da10ad). Unmanaged components in archetype chunks, World, Entities with generation-checked handles, CommandBuffer, component-descriptor source generator with golden tests, randomized differential Cases against a reference model (35 Core Cases on CoreCLR/NativeAOT/WASM). TextHandle field location deferred to ticket 07.
