---
kind: ticket
title: Audio output Backends
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [13, 27, 45]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T11:19:58Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0025, 0033).

**What to build:** The Software mixer Backend on SDL3 audio for desktop and the WebAudio Backend for the browser, with the widened Audio Lock.

**Acceptance criteria**
- [ ] The Software Backend plays through SDL3 audio on a CI runner with a dummy audio driver and matches the offline mix.
- [ ] The WebAudio Backend produces output in headless Chromium after a user gesture and reports the Audio Lock before it.
- [ ] The `[UnmanagedCallersOnly]` mixer callback uses no JIT-dependent paths.
