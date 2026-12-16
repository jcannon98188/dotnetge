---
kind: ticket
title: Browser publish and Chromium lane
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [28]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T05:36:45Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0006, 0027, 0029).

**What to build:** The Browser launcher and Mono AOT publish, the memory-budget check, and the headless Chromium CI lane (Chromium for Testing pinned in the Oracle manifest).

**Acceptance criteria**
- [ ] A published browser build loads and runs in headless Chromium in CI.
- [ ] The memory-budget check fails a build that exceeds the budget.
