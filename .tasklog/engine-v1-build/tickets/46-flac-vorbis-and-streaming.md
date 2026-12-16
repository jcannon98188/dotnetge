---
kind: ticket
title: FLAC, Vorbis and streaming
status: resolved
blocked_by: [45]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T17:53:12Z
---

## Question

Parent spec: `engine-architecture/spec` (ADR 0025).

**What to build:** Managed FLAC and Vorbis decoders and budgeted, chunked streaming playback.

**Acceptance criteria**
- [ ] Decoder output matches the reference decoders' recorded output within named tolerances (FLAC exactly).
- [ ] Streaming stays within its per-Frame budget and decoded stream buffers are releasable on a `MemoryWarning`.

## Answer

FLAC and Vorbis decoders plus the streaming service and Audio Source streams are in (merged as 08cacff). build.cmd ci exit 0 on the merged tip. AC1: FLAC is bit-exact against recorded ffmpeg output; Vorbis is within the vorbis-pcm16-lsb tolerance of 2 LSB, not the ADR's 1, because ffmpeg truncates x*32767. AC2: streaming stays within the per-Frame decode budget and NotifyMemoryWarning releases decoded buffers. Carry-over: WebAudio streaming is not implemented (the browser Backend decodes the whole file into a clip; Shim chunk scheduling is open); Vorbis floor type 0 is rejected; streams are not hot-reload aware; a Frame decodes less than budget plus one unit; a memory warning causes a short silent gap while the stream re-decodes and a Voice on an unsent stream keeps its queued frames; the Linux ffmpeg Oracle builds are pinned but unverified.
