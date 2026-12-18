---
kind: ticket
title: Alpha-masked shadows
status: claimed
claimed_by: implementer-06
blocked_by: [3]
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-17T23:55:59Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` tickets 24 and 43.

**What to build:** Alpha-masked Materials cast opaque shadows today. The shadow pass must sample the Material's base-colour alpha and discard below the cutoff, with its own pipeline variant.

**Acceptance criteria**
- [ ] A Material with alpha mask mode casts a shadow with the same cut-out shape as its surface.
- [ ] Opaque Materials keep the cheaper no-sample shadow pipeline.
- [ ] Image goldens on all three Backends; instancing (ticket 4) works with masked shadows if it has landed.
