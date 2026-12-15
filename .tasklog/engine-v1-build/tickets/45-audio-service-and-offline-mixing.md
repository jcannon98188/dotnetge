---
kind: ticket
title: Audio Service and offline mixing
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [6, 11]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T19:34:40Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0025, 0033).

**What to build:** The Audio Service, the Mixer asset, WAV decoding, the Null and Offline Backends, and the pause-all command issued in the final `Suspending` Frame and undone on `Resumed`.

**Acceptance criteria**
- [ ] Offline mixing output matches a reference mix within named tolerances.
- [ ] The audio pause-all Case passes: no audio replays after the final Frame.
- [ ] `AudioLockChanged` fires on platform-denied output.
