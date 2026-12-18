# The Vulkan Backend keeps one bare instance alive for the life of the process, so the NVIDIA driver survives Backends being made and dropped

The Vulkan test project crashed natively (exit code `0xC0000005`, an access violation, the test process gone with no managed stack) on the developer machine whenever other builds and GPU work were running beside it (showcase-demos/20). This records what was found, the one change that stops it, and what stays unknown.

**What crashed.** Under load, a process that makes and drops Vulkan Backends in a loop dies inside the NVIDIA driver (`nvoglv64.dll`, through the loader `vulkan-1.dll` and, with validation on, the Khronos layer). The faulting address is in no module (Windows reports module `unknown`), which is a jump through a bad pointer. The crash lands in `vkCreateDevice`, `vkDestroyDevice` or `vkDestroyInstance`; a hung process was also caught spinning in `vkDestroyDevice`. The whole suite makes dozens of Backends (the Case adapter, the presentation, device-loss and Graphics Service tests), so it is that loop.

**What it is not.** Window order (the window destroyed before the Backend, or after) made no difference; the presentation tests alone and the device-loss tests alone did not crash; the Frame, the swapchain and the validation layer are not needed: a loop of `vkCreateInstance`, `vkCreateDevice`, `vkDestroyDevice`, `vkDestroyInstance` with no queue work at all crashes at the same rate, and a loop of only `vkCreateInstance` and `vkDestroyInstance` (with adapter enumeration) did not crash in 40 runs. The engine has no finalizers in the Rhi code. The crash is on `main` as well as on the integration branch, so none of the tickets in between introduced it. Turning the machine's implicit Vulkan layers off lowered the rate but did not remove it.

**The change.** `VulkanInstance.Create` makes one bare `VkInstance` the first time it runs (no extensions, no layers) and never destroys it. With it alive, the same 100-Backend loop did not crash in 20 runs under the load that crashed 15 of 20 without it, and the full Vulkan suite stopped crashing under that load. The instance is tiny and the driver keeps per-process state for a loaded Vulkan loader anyway, so holding it costs nothing a Game would notice, and a Game that starts one Backend and exits never sees a difference.

**What stays unknown.** The faulting code is inside the vendor driver and has no symbols, so why the driver fails when the process's last instance is destroyed and a new one made is inferred, not shown: the driver library stays loaded across the drop (checked with the module list), so it is not the library being unloaded, and the cause is inside the driver's own process-wide state. The change is a workaround whose evidence is the A/B under identical load, not a fix of the driver. If a driver release fixes it, the instance can be removed; `BackendChurnTests` holds both the workaround (a resident instance outlives every Backend) and the loop that crashed.

**Edges to keep.** The instance must stay a plain `vkCreateInstance` with nothing enabled, so it cannot fail on a machine where the real one works; if it does fail the real instance fails the same way and reports it, so the result is ignored. It is made after the loader is loaded and before anything else, and it is never destroyed, not even at shutdown: destroying it on exit would put the process back in the crashing sequence. Anything that wants "no Vulkan state left in the process" cannot have it, and nothing in the engine does.

## Considered Options

- **Fix the driver**: not possible here. The faulting code is inside the NVIDIA driver and has no symbols, so the cause there is inferred from A/B runs and not shown.
- **Keep one bare `VkInstance` alive for the life of the process**: chosen. It is a plain `vkCreateInstance` with nothing enabled and it is never destroyed.
- **Turn the machine's implicit Vulkan layers off**: tried. It lowered the rate of the crash and did not remove it.
- **Change the order the window and the Backend are destroyed in**: tried, and it made no difference.
- **Skip, retry or loosen the tests that crash**: not done. No test was skipped, retried or loosened to hide the crash.

## Consequences

- Under 10 concurrent copies of the Vulkan test executable and 16 CPU burner threads, the unfixed suite crashed in 13 of 30 runs (one a hang killed after 30 minutes), and with the instance held the suite passed 30 of 30 beside it. The 100-Backend loop went from 16 of 20 runs failing to 0 of 20. This is one NVIDIA machine and synthetic load; other GPUs and drivers were not tried.
- The crash predates this effort: `main` failed 18 of 20 runs of the bare Backend loop and the tip 19 of 20 in the same sitting. It is a bisect of one point on each, not per ticket.
- There is no deterministic failing test. `BackendChurnTests` pins the mechanism (the resident instance exists and outlives a Backend), which holds the workaround in place and cannot show that it works, because the state it asserts is the one the workaround makes. Its second test makes and drops 40 Backends, and it passes with or without the workaround on an idle machine; only under the load of the A/B does it tell the two apart. The test names and comments say so.
- The resident instance is held on purpose and is not a leak: the instance is tiny, and the driver keeps per-process state for a loaded Vulkan loader anyway. Destroying it at shutdown would put the process back in the crashing sequence, and nothing in the engine wants "no Vulkan state left in the process".
- If a driver release fixes the fault, the instance and this ADR can be removed after the loop is run again.
