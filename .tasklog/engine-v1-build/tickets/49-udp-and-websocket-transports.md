---
kind: ticket
title: UDP and WebSocket Transports
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [48]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T05:05:42Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0005, 0006).

**What to build:** The UDP Transport (native) and the WebSocket Transport (native and browser; the browser has WebSocket only).

**Acceptance criteria**
- [ ] Both Transports pass the Transport Conformance Suite.
- [ ] A client and server converge over each in an integration test.
- [ ] The browser build exposes only the WebSocket Transport.
