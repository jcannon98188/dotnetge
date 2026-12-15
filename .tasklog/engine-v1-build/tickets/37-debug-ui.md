---
kind: ticket
title: Debug UI
status: open
blocked_by: [36]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15
---

## Question

Parent spec: `engine-architecture/spec` (ADR 0012).

**What to build:** The immediate-mode Debug UI, stripped from Release builds.

**Acceptance criteria**
- [ ] Debug UI renders an inspector panel in a debug build; image test matches a golden.
- [ ] The Debug UI is absent from Release builds.
