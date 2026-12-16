---
kind: ticket
title: Browser publish and Chromium lane
status: resolved
blocked_by: [28]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T06:35:45Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0006, 0027, 0029).

**What to build:** The Browser launcher and Mono AOT publish, the memory-budget check, and the headless Chromium CI lane (Chromium for Testing pinned in the Oracle manifest).

**Acceptance criteria**
- [ ] A published browser build loads and runs in headless Chromium in CI.
- [ ] The memory-budget check fails a build that exceeds the budget.

## Answer

Merged to integration/engine-v1-build as f24c9aa (tree identical to the implementer's verified head 022d6be). Mono AOT publish of the browser launcher, Boot Manifest file, `eng/browser-budget.json` memory-budget check (DNGE0410 bundle, DNGE0411 linear memory, proved on every run by deliberate over-budget builds) and the Chromium `browser` lane (worker and same-thread placements) all passed in the implementer's `.\build.cmd ci` run on Windows with wasm-tools installed. Unverified: Linux/arm64, the Merge Gate wasm-tools install step and 45-minute timeout on GitHub runners, WebGPU/real-GPU adapters (SwiftShader only; canvas presentation from ticket 28 still missing). The merger's own CI run skipped the browser lane because its dotnet lacks the wasm-tools workload, so its exit 0 is not evidence for that lane.
