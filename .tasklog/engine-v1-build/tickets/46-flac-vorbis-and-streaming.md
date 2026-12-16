---
kind: ticket
title: FLAC, Vorbis and streaming
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [45]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T15:43:21Z
---

## Question

Parent spec: `engine-architecture/spec` (ADR 0025).

**What to build:** Managed FLAC and Vorbis decoders and budgeted, chunked streaming playback.

**Acceptance criteria**
- [ ] Decoder output matches the reference decoders' recorded output within named tolerances (FLAC exactly).
- [ ] Streaming stays within its per-Frame budget and decoded stream buffers are releasable on a `MemoryWarning`.
