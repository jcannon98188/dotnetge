---
kind: ticket
title: Browser Platform Layer
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [10]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T19:34:39Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0006, 0016).

**What to build:** The own browser Shim and Worker Host with a versioned handshake, input posted at event time, Surface and Storage, and a same-thread fallback, so the headless Game runs on Mono WASM in Chromium.

**Acceptance criteria**
- [ ] The headless Game runs on Mono WASM in headless Chromium and passes the Platform Layer Conformance Suite.
- [ ] The versioned handshake rejects a mismatched Shim.
- [ ] The same-thread fallback runs the same Cases.
