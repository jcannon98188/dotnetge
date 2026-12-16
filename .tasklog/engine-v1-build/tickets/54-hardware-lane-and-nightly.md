---
kind: ticket
title: Hardware Lane and nightly
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [3, 20]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T06:35:57Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0020, 0027).

**What to build:** The self-hosted GPU Hardware Lane, the nightly run (fresh random seeds, Oracle drift checks, benchmarks) and the release gate on the exact commit.

**Acceptance criteria**
- [ ] The Hardware Lane runs the Backend result tests and image tests on a real GPU.
- [ ] The nightly run uses fresh seeds and fails on recorded-output drift.
- [ ] A release cannot proceed unless the Hardware Lane passed on the exact commit.
