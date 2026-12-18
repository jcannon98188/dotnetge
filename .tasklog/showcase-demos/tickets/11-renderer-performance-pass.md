---
kind: ticket
title: Renderer performance pass
status: claimed
claimed_by: implementer-11
blocked_by: [1, 2, 4]
tags: [ready-for-agent, perf]
created: 2026-12-16
updated: 2026-12-18T02:57:13Z
---

## Question

Parent spec: `showcase-demos/spec`; uses the baseline from ticket 1 and instancing from ticket 4.

**What to build:** A measured performance pass over the 2D, 3D and particle renderers and the Graphics Service: sprite and particle batching, per-frame buffer upload strategy, Command Encoder and Command Stream overhead, transient-texture pool churn, culling, sort cost (including the shared camera ordering), and CPU-GPU pacing. Profile first on the real GPU, and measure the CPU side and the GPU side separately.

**Acceptance criteria**
- [ ] Every change cites the baseline number it targets and reports before and after, with noise quantified.
- [ ] The sprite, particle and mesh baseline scenes meet targets set in this ticket from the baseline (recorded with their reason), or the ticket states honestly which target was not met and why.
- [ ] Image goldens and Recordings are unchanged, or each re-record has a recorded reason.
- [ ] Browser WebGPU Command Stream replay cost is measured and reported, or listed as unmeasured.
