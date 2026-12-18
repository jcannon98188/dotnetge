---
kind: fix
packages: DotNetGE.Rhi.Vulkan
---
The Vulkan Backend no longer crashes the process natively when many Backends are made and dropped under CPU load. On the NVIDIA driver, destroying the process's last `VkInstance` and making the next one could fault inside `vkCreateDevice`, `vkDestroyDevice` or `vkDestroyInstance` (exit code `0xC0000005`); the test project hit this in about half of its runs while other builds ran beside it. The Backend now keeps one bare instance alive for the life of the process (ADR 0044), and the same loop that crashed 15 of 20 runs under load crashed none. The cause inside the driver is inferred from that comparison, not shown. The public API does not change.
