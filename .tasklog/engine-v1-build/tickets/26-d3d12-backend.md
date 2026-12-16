---
kind: ticket
title: D3D12 Backend
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [13, 15, 25]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T06:35:58Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0008, 0009).

**What to build:** D3D12 bindings (DXIL gate, hand-written DXGI) and the D3D12 Backend. It becomes the Windows default only once the DXIL gates pass.

**Acceptance criteria**
- [ ] The Backend passes the Backend Conformance Suite on WARP.
- [ ] Image tests on WARP match goldens from the Vulkan reference Backend within named tolerances.
- [ ] The Windows default Backend stays Vulkan until the DXIL gates pass in CI.
