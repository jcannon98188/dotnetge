---
kind: ticket
title: Vulkan bindings and Backend
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [13, 15, 16]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T23:27:35Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0008, 0033).

**What to build:** A `vk.xml`-driven binding generator and the Vulkan reference Backend: swapchain on the desktop window, the Baseline formats and Limits, the asynchronous readback contract, and recoverable surface loss (zero-size Surface, surface and swapchain recreated on a new Surface generation, in-flight Frames drained in the final `Suspending` Frame). Device loss stays fatal.

**Acceptance criteria**
- [ ] The Vulkan Backend passes the full Backend Conformance Suite including result tests (clears, copies, compute with readback, every Baseline format and Limit) on a software adapter.
- [ ] Bindings regenerate without diff; drift fails CI.
- [ ] A simulated surface loss recovers; a simulated device loss is fatal with a clear error.
