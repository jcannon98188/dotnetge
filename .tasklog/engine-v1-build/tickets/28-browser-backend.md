---
kind: ticket
title: Browser Backend
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [16, 18, 27]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T00:21:13Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0006, 0008, 0022).

**What to build:** The browser WebGPU Backend: a packed Command Stream with its schema generator, the main-thread executor, Completion Records, asynchronous pipeline creation and the Boot Manifest.

**Acceptance criteria**
- [ ] A triangle renders in headless Chromium through the browser Backend.
- [ ] The Backend passes the applicable Backend Conformance Suite in headless Chromium.
- [ ] Command Stream schema generation has golden generated-source tests.
