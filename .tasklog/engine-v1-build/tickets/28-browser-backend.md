---
kind: ticket
title: Browser Backend
status: resolved
blocked_by: [16, 18, 27]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T05:36:13Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0006, 0008, 0022).

**What to build:** The browser WebGPU Backend: a packed Command Stream with its schema generator, the main-thread executor, Completion Records, asynchronous pipeline creation and the Boot Manifest.

**Acceptance criteria**
- [ ] A triangle renders in headless Chromium through the browser Backend.
- [ ] The Backend passes the applicable Backend Conformance Suite in headless Chromium.
- [ ] Command Stream schema generation has golden generated-source tests.

## Answer

Implemented and merged into integration/engine-v1-build as 4033d1f. `.\build.cmd ci` exits 0. Browser WebGPU Backend (generated bindings with golden tests, Node/JS executor, Completion Record protocol) passes all 72 RHI conformance Cases in headless Chromium (Rhi.WebGpu 72, Rhi.WebGpu.Triangle 1, Rhi.WebGpu.Executor 39, WebGpu.Tests 24); the triangle renders in Chromium. Fixed along the way: Completion Record header widened (kind in low 8 bits, length in words in high 24) so records over about 256 KiB work, with a 2 MiB readback test on both sides; the Chromium page requests maxColorAttachmentBytesPerSample 64 for eight colour attachments. Unverified or not done: canvas presentation, IPresentingBackend and the backbuffer are not implemented; no launcher-generated Boot Manifest is wired into the page (the conformance page builds its own); same-thread placement is unit-tested only, not run in real Chromium; only the SwiftShader adapter was tested, not a hardware GPU; the 64-byte colour-attachment requirement is a WebGPU-specific limit not in the RHI Limit enum, so an adapter offering only 32 would fail the Boot Manifest check.
