---
kind: ticket
title: Vulkan tests crash natively under load
status: resolved
tags: [ready-for-agent, bug]
created: 2026-12-18
updated: 2026-12-18T13:04:16Z
---

## Question

Parent spec: `showcase-demos/spec`.

**Problem:** `DotNetGE.Rhi.Vulkan.Tests` crashes natively with an access violation (exit code 0xC0000005) in the full test or CI run. The implementer of ticket 13 saw it in the first CI run of its branch (the same project passed 110 of 110 four times in a row when run alone), and then reproduced it on the integration tip `26beba4` in 2 of 3 `build.cmd test` runs while another implementer's CI was running on the machine. A clean tip run (1,282 tests, 0 failed) also happened, so it depends on load or timing. Earlier in this effort the full CI of integration tip ae5f65a passed with these tests, so it may be new, or only newly visible.

**Why it matters:** An access violation in a Backend is a memory-safety bug (a use after free, a missing wait before a resource is destroyed, a race between the frame retire path and the device teardown), not an ordinary flake. It can corrupt a real application, not only fail a test, and it fails the merge gate for everyone.

**What to do:** (1) Reproduce it: run `DotNetGE.Rhi.Vulkan.Tests` in a loop while another build or test run loads the machine, and record how often it fails. (2) Find which test and which call it dies in (a crash dump, `DOTNET_DbgEnableMiniDump`, or running with a per-test timeout and a log of the test in progress, and the Vulkan validation layers if available). (3) Bisect: say whether it happens on `main` (31f101e) and, if not, which showcase-demos commit introduced it (candidates: the Vulkan and RHI changes of tickets 02, 03, 04, 05 and 08, the frame-allocation work of ticket 16, the sprite batcher of ticket 18, ticket 11's pacing changes). (4) Fix the cause in the Backend or the tests, with a Case that fails without the fix where that can be made to happen deterministically, or an explanation of why not.

**Acceptance criteria**
- [ ] The failure rate before the fix is recorded (runs and failures, with the load used).
- [ ] The cause is named with the evidence that shows it (the test, the call, and why it faults), or the ticket states honestly that it could not be found and what was ruled out.
- [ ] After the fix the project passes 30 of 30 runs under the same load.
- [ ] The bisect result is recorded: present on `main` or introduced by which commit.
- [ ] No test is skipped, retried or loosened to hide the crash.

## Follow-ups

Keep the resident instance until a driver release fixes this; retest then and remove it and the ADR if it is no longer needed.

## Answer

Done on branch `worktree-agent-a74a2370f086f185a` (head 57d4a58), merged into `integration/showcase-demos` with a merge commit (the branch was based before ticket 14) and the ADR renumbered from 0044 to 0046 (comment, fragment and doc references only). Full CI exit 0 on 57d4a58; the merge result was not re-run in full CI.

- Cause: on the NVIDIA driver, a process that makes and drops many Vulkan backends crashes under CPU load. Each drop destroys the process's last `VkInstance`, and the next one faults inside the driver in `vkCreateDevice`, `vkDestroyDevice` or `vkDestroyInstance`. The cause inside the driver is inferred from A/B runs, not shown directly; the driver has no symbols. Fix: in `src/Rhi.Vulkan/VulkanInstance.cs` the first `VulkanInstance.Create` makes one bare instance and keeps it for the life of the process. The public API does not change.
- Failure rate before the fix, under 10 concurrent copies of the Vulkan test exe plus 16 CPU burner threads on top of the other implementers' work: the full suite crashed in 12 of 30 runs plus 1 hang killed after more than 30 minutes (13 of 30 failed); earlier runs under the same load 51 of 100, 10 of 32 and 3 of 24 at 4 processes; ambient load alone 0 of 12.
- Evidence: a loop of only `vkCreateInstance`, adapter enumeration and `vkDestroyInstance` did not crash (0 of 40); adding `vkCreateDevice` and `vkDestroyDevice` crashed in 35 of 40; backend create and drop alone, no frames, 36 of 40. With the anchor instance held, the 100-backend loop went from 16 of 20 failing to 0 of 20; the fixed engine 0 of 20 against 15 of 20 unfixed. The driver library stays loaded after the drop, so it is not an unload race. Ruled out: window destroy order, the presentation tests alone, the device-loss tests alone, finalizers in the Rhi code, validation or frames being needed, the implicit Vulkan layers (disabling them lowered the rate but did not remove it).
- After the fix: the suite passed 30 of 30 under the same load while the unfixed suite, run at the same time, failed 13 of 30.
- Bisect: `main` (31f101e), built in a detached worktree, failed 18 of 20 on the bare-backend loop and the tip 19 of 20 in the same run, so the crash predates every candidate ticket (02, 03, 04, 05, 08, 11, 16, 18). It is not a regression from this effort.
- No test skipped, retried or loosened. `BackendChurnTests` is new: one test checks that the resident instance exists and outlives a backend, the other makes and drops 40 backends. The driver fault cannot be provoked on demand, so there is no deterministic red test; the churn test catches a regression only probabilistically.

Not verified: the root cause in the driver; other GPUs and drivers (only this NVIDIA machine); the A/B ran under synthetic load; the bisect was one point on `main` and one on the tip, not per ticket.
