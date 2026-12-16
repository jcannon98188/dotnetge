---
kind: ticket
title: Managed DXIL backend
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [18]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T00:33:42Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0009, 0020). This is a large ticket; split by lowering / resource model / validator gate if it overflows a context window.

**What to build:** The Shader Compiler's DXIL backend, lowering IR to `dx.op`, with the resource model and signature handling.

**Acceptance criteria**
- [ ] Output passes the DXC validator on Windows and Linux.
- [ ] Derived parts are byte-identical to dxc output.
- [ ] Differential execution on WARP matches expected results for the shader corpus.
