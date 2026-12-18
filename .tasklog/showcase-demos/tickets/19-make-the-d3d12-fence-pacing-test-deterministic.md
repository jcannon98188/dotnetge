---
kind: ticket
title: Make the D3D12 fence pacing test deterministic
status: resolved
blocked_by: [11]
tags: [ready-for-agent, tests]
created: 2026-12-18
updated: 2026-12-18T10:22:31Z
---

## Question

Parent spec: `showcase-demos/spec`; follows ticket 11 (renderer performance pass), which added `tests/DotNetGE.Rhi.D3D12.Tests/FencePacingTests.cs` and the `FenceBlockedWaits` counter on the D3D12 Backend.

**Problem:** The Case `Waiting_for_a_Frame_the_GPU_has_not_finished_blocks_on_the_fence_instead_of_sleeping_in_timer_ticks` asserts `FenceBlockedWaits > 0`. That is only true when the GPU is still busy after the 200-iteration `Sleep(0)` spin in `D3D12Backend.WaitFence`. On a busy machine the spin runs slowly, the GPU finishes first, the counter stays 0 and the Case fails. It has failed the full CI of three implementers (tickets 16, 18 and 13) on code they did not touch, and it passed 3 to 6 of 6 times when run alone. It is a merge gate that depends on timing, so it fails for the wrong reason and can hide a real regression.

**What to build:** Make the Case deterministic. Options, in order of preference: give the wait a seam the Case can drive (an injected or internal hook, in the style of the repo's other tests) so the test makes the GPU look unfinished for longer than the spin without depending on real GPU speed; or make the test submit enough GPU work that the wait always outlasts the spin and assert on a lower bound that holds on any machine; or, if neither can be made certain, replace the assertion with one that cannot fail from timing and say what it no longer proves. The Case must still fail if `WaitFence` goes back to `Thread.Sleep(1)` after the spin (show that by temporarily restoring the sleep, and record that you did). Do not loosen it to pass.

**Acceptance criteria**
- [ ] The Case passes 30 of 30 runs in a row on this machine while another build or test run is using the CPU (state what load you used).
- [ ] The Case fails when `WaitFence` sleeps for a timer tick after the spin again (shown by a temporary change, which is reverted).
- [ ] No production behaviour of the wait changes; the p95 and p99 of the D3D12 particles scene are not worse (one alternated before/after run is enough).
- [ ] The ticket states what the Case proves and what it does not.

## Answer

Done on branch `worktree-agent-a8e97365e727b579a` (head d5c6e31), merged to `integration/showcase-demos`. Full CI exit 0 on that commit.

- Change: `D3D12Backend` now has an internal `SpinsBeforeBlocking { get; set; }` defaulting to `DefaultSpinsBeforeBlocking` (200, the old constant). It is the only production change and it does not alter how the wait behaves. The Case in `tests/DotNetGE.Rhi.D3D12.Tests/FencePacingTests.cs` sets it to 0, so the wait always goes straight to the fence and `FenceBlockedWaits` no longer depends on how fast the GPU is. `docs/engine/performance.md` says what the Case proves and does not prove. No `changes/` fragment (test-only, internal seam, no public API change).
- Passes 30 of 30 runs (30 separate processes) under 16 busy-loop threads on the 16-logical-CPU machine plus the real builds and GPU work of tickets 13 and 14. Control: the old Case under the same load failed 10 of 10.
- Fails when the wait sleeps again: with the kernel wait replaced by a `Thread.Sleep(1)` loop and the counter increment removed, the Case failed 3 of 3 with `Assert.IsTrue(backend.FenceBlockedWaits > 0)`. Reverted.
- Frame times: particles on D3D12 in alternated before/after pairs (10 rounds, two sets of 5, under shared load): medians identical (0.073 and 0.067 ms at 4,096 and 16,384; 0.141 against 0.143 ms at 65,536). p95 and p99 medians were slightly higher after (p99 at 65,536: 0.723 against 1.016 ms) but the ranges overlap heavily with occasional 3 to 6 ms outliers on both builds. 'Not worse' is not shown with a separable result; neither build shows the old 15 ms tail. Partly met.

What the Case proves: the path after the spin is the kernel fence wait and not a sleep loop. What it does not prove: that the wait is fast, that the spin has any particular length, or that a wait ever really outlasted the GPU (the counter also rises when the GPU had already finished). It no longer exercises the spin phase.

Not verified: if the GPU finishes a Frame between `EndFrame` and `WaitIdle` the wait is skipped; all 12 loop iterations would have to be skipped for the Case to fail, and it did not happen in 30 loaded runs.
