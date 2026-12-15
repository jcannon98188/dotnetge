---
kind: ticket
title: RHI and null Backend
status: resolved
blocked_by: [2]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T18:08:08Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0008, 0020).

**What to build:** The WebGPU-shaped RHI API with generational handles, deferred destruction, single-use Command Encoders, bind-layout validation and the validation layer, plus the null Backend that records the command streams it accepts, and the API-semantics subset of the Backend Conformance Suite.

**Acceptance criteria**
- [ ] The null Backend passes the API-semantics Conformance subset.
- [ ] Validation layer reports named diagnostics for misuse.
- [ ] Recorded command streams are assertable in tests.
- [ ] The Conformance Suite ships as a package and is capability-tagged.

## Answer

Merged into integration/engine-v1-build (02c76a3). RHI shaped like WebGPU, null Backend, validation layer with named diagnostics, Command Stream encoder/decoder (handwritten schema; ticket 28 replaces with generator), shipped capability-tagged conformance suite DotNetGE.Conformance.Rhi (46 Cases pass on CoreCLR/NativeAOT/WASM). Device ctor internal, creation via unstable DeviceFactory. No GPU-result Cases yet (arrive with real Backends).
