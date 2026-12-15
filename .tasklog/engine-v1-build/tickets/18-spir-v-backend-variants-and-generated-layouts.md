---
kind: ticket
title: SPIR-V backend, variants and generated layouts
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [17]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T22:48:59Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0009, 0022).

**What to build:** SPIR-V emission from the IR, `#import`, `#require` and `#optional`, the variant selector, and bind and vertex layouts generated from shader reflection.

**Acceptance criteria**
- [ ] All emitted SPIR-V passes `spirv-val`.
- [ ] Variant selection produces the expected module set for Requirement combinations.
- [ ] Generated layouts match reflection and golden generated-source tests.
