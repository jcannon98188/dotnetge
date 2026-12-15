---
kind: ticket
title: Prediction and lag compensation
status: open
blocked_by: [8, 48]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15
---

## Question

Parent spec: `engine-architecture/spec` (ADR 0005).

**What to build:** Automatic value-only client prediction using the Prediction Set and rewind ring, and server-side lag compensation.

**Acceptance criteria**
- [ ] A predicted client reconciles to the authoritative state under injected latency and loss.
- [ ] Lag-compensated hit checks match a reference on scripted scenarios.
- [ ] The Fixed Update catch-up and tick-clock resync paths are exercised.
