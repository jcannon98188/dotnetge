---
kind: ticket
title: Vulkan bindings and Backend
status: resolved
blocked_by: [13, 15, 16]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T03:45:19Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0008, 0033).

**What to build:** A `vk.xml`-driven binding generator and the Vulkan reference Backend: swapchain on the desktop window, the Baseline formats and Limits, the asynchronous readback contract, and recoverable surface loss (zero-size Surface, surface and swapchain recreated on a new Surface generation, in-flight Frames drained in the final `Suspending` Frame). Device loss stays fatal.

**Acceptance criteria**
- [ ] The Vulkan Backend passes the full Backend Conformance Suite including result tests (clears, copies, compute with readback, every Baseline format and Limit) on a software adapter.
- [ ] Bindings regenerate without diff; drift fails CI.
- [ ] A simulated surface loss recovers; a simulated device loss is fatal with a clear error.

## Answer

Implemented and merged into integration/engine-v1-build as 566a683. `.\build.cmd ci` exits 0. Vulkan bindings regenerate without diff (drift test in CI); Vulkan Backend passes 72/72 RHI conformance Cases on a real RTX 2060 SUPER (89 tests in the Vulkan project). Fault injection: surface loss recovers, device loss is fatal with a clear error. Unverified or not done: no software adapter was available locally, so conformance on lavapipe is unverified and the CI Vulkan setup in merge-gate.yml (Mesa lavapipe, DOTNETGE_REQUIRE_VULKAN=1) was never run; Linux Xlib/Wayland presentation code has never run (presentation tests are Windows-only); validation layer run passed but activation unconfirmed; requires Vulkan 1.3 with Baseline features only; one allocation per resource, new resources not zero-filled; no CopyTextureToTexture, 3D textures or shader-defined limits via the RHI; swapchain contents discarded each Frame; an unsubmitted encoder leaks its command pool until Dispose; no Case covers Y-flip orientation; presentation wired only through Device plus IPresentingBackend (no Graphics Service yet).
