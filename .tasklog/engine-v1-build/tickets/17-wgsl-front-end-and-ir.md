---
kind: ticket
title: WGSL front-end and IR
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [3, 15]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T18:08:08Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0009, 0020).

**What to build:** The managed Shader Compiler front-end: WGSL parsing, validation and the intermediate representation. This is a large ticket; if it overflows a context window, split by parse / validate / IR lowering while keeping the corpus gate.

**Acceptance criteria**
- [ ] Accept and reject verdicts agree with Tint and naga over the WebGPU CTS corpus and the project's own corpus (recorded outputs, drift-checked).
- [ ] Rejections carry stable named diagnostics.
- [ ] The compiler runs on CoreCLR as build and dev tooling only.
