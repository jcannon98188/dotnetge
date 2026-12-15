---
kind: ticket
title: Platform Layer Conformance Suite and out-of-tree sample
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [6]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T18:44:41Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0016, 0020, 0033).

**What to build:** The shipped Platform Layer Conformance Suite package with lifecycle Cases (final `Suspending` Frame, Storage write completion and atomic replace, zero-size Surface, Frames withheld while suspended), plus a callback-driven stub layer in an out-of-tree sample built from packed packages only, whose `Run` returns early.

**Acceptance criteria**
- [ ] The managed headless layer passes the suite.
- [ ] The out-of-tree stub layer builds from packed packages only and passes the suite.
- [ ] A deliberately broken layer fails the named lifecycle Cases.
