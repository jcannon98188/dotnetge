---
kind: ticket
title: Vulkan tests crash natively under load
status: claimed
claimed_by: implementer-20
tags: [ready-for-agent, bug]
created: 2026-12-18
updated: 2026-12-18T09:21:24Z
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
