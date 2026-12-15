---
kind: ticket
title: RHI and null Backend
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [2]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T17:37:31Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0008, 0020).

**What to build:** The WebGPU-shaped RHI API with generational handles, deferred destruction, single-use Command Encoders, bind-layout validation and the validation layer, plus the null Backend that records the command streams it accepts, and the API-semantics subset of the Backend Conformance Suite.

**Acceptance criteria**
- [ ] The null Backend passes the API-semantics Conformance subset.
- [ ] Validation layer reports named diagnostics for misuse.
- [ ] Recorded command streams are assertable in tests.
- [ ] The Conformance Suite ships as a package and is capability-tagged.
