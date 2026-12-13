---
kind: ticket
title: CI pipeline, platform lanes and release gates
status: open
type: grilling
blocked_by: [27, 31]
created: 2026-12-11
updated: 2026-12-11
---

## Question

Decide the CI structure that runs the oracles and enforces the standing rules.

Questions to settle:
- The desktop NativeAOT and trim-compatibility publish gate on Windows and Linux (ADR 0006), and the analyzers that enforce the no-reflection rule.
- The browser lane: headless Chromium on software adapters, how Firefox and Safari are covered, and the non-blocking CoreCLR-WASM smoke lane (ADR 0006).
- GPU runners versus WARP and software Vulkan, and which suites run where; hardware-dependent differential D3D12 execution.
- Start-up reason-code tests and the headless lane.
- Gates for merging and for releases, performance regression tracking, and what agent workflows need from CI (fast feedback, structured output).
