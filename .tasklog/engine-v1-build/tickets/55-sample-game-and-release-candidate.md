---
kind: ticket
title: Sample game and release candidate
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [29, 36, 39, 45, 48, 51, 53, 54]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T12:26:34Z
---

## Question

Parent spec: `engine-architecture/spec` (whole spec).

**What to build:** A small 2D sample Game using the packages end to end (rendering, GUI, physics, audio, networking, HMR in dev) with a recorded Recording, a desktop build and a browser build, and a release-candidate build through the release pipeline.

**Acceptance criteria**
- [ ] The sample builds and runs on desktop and in the browser.
- [ ] Its Recording replays in the Merge Gate with matching World-hash checkpoints.
- [ ] A release candidate is produced by the release pipeline after the Hardware Lane passes on its exact commit.
