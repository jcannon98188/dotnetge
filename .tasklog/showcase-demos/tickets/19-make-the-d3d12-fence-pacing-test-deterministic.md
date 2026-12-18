---
kind: ticket
title: Make the D3D12 fence pacing test deterministic
status: claimed
claimed_by: implementer-19
blocked_by: [11]
tags: [ready-for-agent, tests]
created: 2026-12-18
updated: 2026-12-18T09:09:37Z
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
