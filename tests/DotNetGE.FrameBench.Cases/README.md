# DotNetGE.FrameBench.Cases

The Cases of the frame-time harness (showcase-demos/01): the statistics, the meter, the report and comparison logic, the five scenes on the CPU and on each Backend, and the stored thresholds and baseline.

- Role: holds the harness to its rules. Statistics and report logic are checked against figures worked out by hand (nearest-rank percentiles of a short list, a spread worked from three repeats, a combined result); the meter is checked against frames that allocate a known number of bytes and frames that allocate nothing; the scenes are checked for determinism and for what they draw.
- Hot-path allocation is a failure, not a number: `The_CPU_scenes_do_not_allocate_on_the_hot_path_beyond_their_budget` and the two GPU scene Cases run the scenes warm at their smaller counts and fail, naming the scene, the count and the bytes, when a frame allocates more than the budget in `eng/frame-bench.json` (zero unless the file gives a reason).
- Stored files: `BaselineCases` reads `eng/frame-bench.json` and `eng/frame-baseline.json` and requires every threshold to have a reason, the baseline to have every scene at every count with its repeats, its hardware identity (CPU, OS, adapter, driver, no software adapter), a Release configuration, a recorded load and the targets it did not measure, and to sit inside the budgets stored beside it.
- Capabilities: the GPU Cases are tagged `framebench.vulkan` and `framebench.d3d12`, which the Host advertises for each Backend that has an adapter. The suite is a hardware suite in `eng/case-counts.json`: it runs on the hardware lane and skips Backends the machine does not have, unless `DOTNETGE_REQUIRE_VULKAN=1` or `DOTNETGE_REQUIRE_D3D12=1` demands them.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `FrameBench`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.FrameBench`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
