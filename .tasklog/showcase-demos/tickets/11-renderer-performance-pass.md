---
kind: ticket
title: Renderer performance pass
status: resolved
blocked_by: [1, 2, 4]
tags: [ready-for-agent, perf]
created: 2026-12-16
updated: 2026-12-18T04:41:52Z
---

## Question

Parent spec: `showcase-demos/spec`; uses the baseline from ticket 1 and instancing from ticket 4.

**What to build:** A measured performance pass over the 2D, 3D and particle renderers and the Graphics Service: sprite and particle batching, per-frame buffer upload strategy, Command Encoder and Command Stream overhead, transient-texture pool churn, culling, sort cost (including the shared camera ordering), and CPU-GPU pacing. Profile first on the real GPU, and measure the CPU side and the GPU side separately.

**Acceptance criteria**
- [ ] Every change cites the baseline number it targets and reports before and after, with noise quantified.
- [ ] The sprite, particle and mesh baseline scenes meet targets set in this ticket from the baseline (recorded with their reason), or the ticket states honestly which target was not met and why.
- [ ] Image goldens and Recordings are unchanged, or each re-record has a recorded reason.
- [ ] Browser WebGPU Command Stream replay cost is measured and reported, or listed as unmeasured.

## Follow-ups

Skip uploading unchanged particle buffers; mesh `WriteObjects` and normal matrices; the per-frame constants of 2-8 KB; scene loop cost in the harness; GPU timestamp queries; a WebGPU frame-time path. Per-draw D3D12 allocation is ticket 16; Physics 2D is ticket 17.

## Answer

Done on branch `worktree-agent-ae35f9c0521bc2b9e`, merged to `integration/showcase-demos` (60d2a66). Full CI exit 0 on that commit. All timings were taken under load on the shared i9-9900KF / RTX 2060 SUPER machine; each before/after pair ran alternately for 5 rounds, figures are the median of the rounds' medians, noise is the range of the rounds.

- 2D batcher: sprites 2,000 / 10,000 / 50,000 on Vulkan 0.277 / 1.360 / 8.429 ms to 0.244 / 1.177 / 7.307 ms; D3D12 0.281 / 1.341 / 8.356 ms to 0.251 / 1.164 / 7.189 ms (about 13% faster).
- 3D batcher: meshes 500 / 2,000 / 8,000 on Vulkan 0.149 / 0.514 / 2.032 ms to 0.128 / 0.423 / 1.645 ms; D3D12 0.162 / 0.514 / 2.008 ms to 0.140 / 0.420 / 1.624 ms (14-19% faster).
- D3D12 fence wait (`D3D12Backend.WaitFence` spun then `Thread.Sleep(1)`, up to a 15.6 ms timer tick): particles 65,536 p95 15.846 ms to 0.155 ms, p99 23.477 ms to 0.177 ms. The particles median moved from 0.109 to 0.146 ms; the harness reports no mean, so any throughput gain is inferred, not measured.
- Particle first-burst fix: `Device.IsPipelineReady` and `ParticleRenderer.IsReady`; the particle Update System waits until the renderer's pipelines are ready. A new Case over the null Backend failed before. Not run in a browser.
- The frame baseline was re-recorded before optimising (6fb9d3b) and at the end (863a0f3); only the 6 GPU rows plus commit and load fields changed.

AC status: (a) done. (b) partly: targets were set from what the measurements reached and recorded with reasons in `docs/engine/performance.md`; particles are GPU-bound here so no CPU target. (c) done: goldens, Recordings and Oracles unchanged, no tolerance loosened; only the frame baseline was re-recorded. (d) not done: browser WebGPU Command Stream replay cost is unmeasured (no WebGPU frame-time path); listed as unmeasured in the docs.

Not verified: no failing-first test for the pure speed-ups (the old and new code give the same pixels; the A/B runs are the only evidence); the pacing test only asserts the wait blocked on the fence; no Case for NaN depth or -0 sort keys; if a pipeline never becomes ready, particles never advance; D3D12 mesh allocation is 7,498-7,594 B/frame after the pacing change against 4,458 before (cause not isolated, inside budget).
