# Performance baseline

The engine has a frame-time harness, `tests/DotNetGE.FrameBench`, that measures five fixed scenes on the real GPU and stores the result with the identity of the machine that produced it. This page says what it measures, how to reproduce it, what the first stored baseline says, how noisy that baseline is, and what it could not measure. The thresholds and the reason for each are in `eng/frame-bench.json`; the stored baseline is `eng/frame-baseline.json`.

A frame time is a fact about one machine. Nothing here is a promise, nothing here gates a merge ([ADR 0027](../adr/0027-ci-gates-merges-on-hosted-runners-and-reserves-hardware-and-wall-clock-for-nightly-and-release.md)), and numbers from a different CPU, GPU or driver are not comparable with these.

## What is measured

Each scene is deterministic for a given entity count (a fixed generator and a frame counter, never the clock) and is measured at three counts so a demo can pick a size.

| Scene | What a frame does | Counts |
| --- | --- | --- |
| `ecs` | A System moves every Entity; one Entity in a hundred is retired and its replacement is spawned through a Command Buffer. | 10,000 / 100,000 / 400,000 |
| `physics2d` | One step of the 2D physics World with a pile of bodies (sleeping off). | 250 / 1,000 / 4,000 |
| `sprites` | The 2D renderer draws sprites into an offscreen 1280 by 720 target through the Graphics Service. | 2,000 / 10,000 / 50,000 |
| `particles` | One Emitter's pool is advanced and drawn. | 4,096 / 16,384 / 65,536 |
| `meshes` | The 3D renderer draws mesh instances. | 500 / 2,000 / 8,000 |

The three GPU scenes run on each Backend the machine lists an adapter for (Vulkan and Direct3D 12 here).

Per result the harness reports the median, p95 (nearest-rank), p99 and max frame time, the bytes allocated per frame (mean and largest frame, from `GC.GetAllocatedBytesForCurrentThread`) and the number of generation 0, 1 and 2 collections. Every run is 5 repeats of 300 frames, each repeat on a freshly built scene after at least 60 warm-up frames and 500 ms.

A frame's time is the CPU's wall time for the whole frame, including any wait the Backend does for the GPU. It is not the GPU's own time, and nothing is presented (see Not measured).

## Reproducing it

```
build.cmd frame-bench                     # measure, judge, write artifacts/frame-bench/results.json and results.md
build.cmd frame-bench --record            # as above, and store the result as eng/frame-baseline.json
build.cmd frame-bench --history <dir>     # as above, and append the result to <dir>/frame-history.ndjson
```

The lane selects the hardware adapter (`DOTNETGE_IMAGE_ADAPTER=hardware`) and requires Vulkan; a software adapter is reported as a failure, because its frame times describe the CPU. Set `DOTNETGE_FRAME_BENCH_LOAD` to a sentence describing what else the machine was doing, and the result carries it. The nightly workflow runs the lane on the self-hosted GPU runner after `build benchmarks` and stores the history (`frame-history.ndjson`) on the orphan `benchmarks` branch beside the other benchmark history; the job fails on a failure or a regression alert.

The lane exits non-zero for a failure (diagnostic `DNGE0424`: a warm frame that allocates more than its budget, a missing result, a software adapter) and with a separate code for a regression alert (`DNGE0425`: the median frame time of a scene is more than 25 percent over the stored baseline or the previous run of the same machine, and over the spread the earlier run measured for itself). Only a baseline or previous run of a comparable machine (same build configuration, CPU, OS and GPUs) is compared; anything else is reported as a note and never alerts. The Cases in `tests/DotNetGE.FrameBench.Cases` run the same judgement on the stored baseline, so a baseline that exceeds its own budgets fails the merge gate while a slow frame never does.

## Hot-path allocation is a failure

A warm frame on the hot path should allocate nothing. The default budget in `eng/frame-bench.json` is zero bytes; a scene that allocates has a budget of `bytesPerFrame + bytesPerEntity * count`, and a budget without a written reason is refused when the file is read. The Cases measure each scene at two counts and fail, naming the scene, the count, the bytes and the reason, when a frame goes over. The budgets today record what the engine does, so they cannot get worse unnoticed; they are not endorsements.

## The first baseline

Recorded 2026-12-17 at commit `d5c58ef`, a Release build, on one machine:

- CPU: Intel Core i9-9900KF @ 3.60 GHz, 16 logical processors
- OS: Windows 10.0.26200 x64, .NET 11.0.0
- GPU: NVIDIA GeForce RTX 2060 SUPER (discrete), driver 32.0.16.2147, on both Vulkan and Direct3D 12
- Load: a shared development machine; up to four other implementers were building and running tests during the run, and the load was not measured. Treat every number as taken under load.

Median frame time (ms), with p99 in brackets:

| Scene | Backend | Count 1 | Count 2 | Count 3 |
| --- | --- | ---: | ---: | ---: |
| ecs | cpu | 0.105 (0.178) | 1.306 (3.137) | 5.441 (9.446) |
| physics2d | cpu | 0.315 (0.508) | 1.252 (1.972) | 9.238 (22.824) |
| sprites | Vulkan | 0.327 (0.834) | 1.630 (3.259) | 9.834 (19.879) |
| sprites | D3D12 | 0.294 (4.703) | 2.135 (15.540) | 9.234 (14.267) |
| particles | Vulkan | 0.059 (0.182) | 0.071 (0.220) | 0.149 (0.701) |
| particles | D3D12 | 0.114 (15.765) | 0.133 (15.926) | 0.155 (15.527) |
| meshes | Vulkan | 0.167 (0.428) | 0.578 (1.034) | 2.233 (3.746) |
| meshes | D3D12 | 0.315 (13.673) | 1.057 (13.135) | 3.013 (9.436) |

Allocation per frame and collections (generation 0 / 1 / 2 over the 300 frames of a repeat):

| Scene | Backend | Count 1 | Count 2 | Count 3 |
| --- | --- | --- | --- | --- |
| ecs | cpu | 24 KB, 0/0/0 | 240 KB, 8/0/0 | 960 KB, 34/0/0 |
| physics2d | cpu | 0 B, 0/0/0 | 0 B, 0/0/0 | 43 KB mean (largest frame 2.4 MiB), 1/1/1 |
| sprites | Vulkan | 2.0 KB, 0/0/0 | 2.0 KB, 0/0/0 | 2.0 KB, 0/0/0 |
| sprites | D3D12 | 4.2 KB, 0/0/0 | 4.2 KB, 0/0/0 | 4.2 KB, 0/0/0 |
| particles | Vulkan | 3.2 KB, 0/0/0 | 3.2 KB, 0/0/0 | 3.2 KB, 0/0/0 |
| particles | D3D12 | 8.1 KB, 0/0/0 | 8.1 KB, 0/0/0 | 8.1 KB, 0/0/0 |
| meshes | Vulkan | 2.0 KB, 0/0/0 | 2.0 KB, 0/0/0 | 2.0 KB, 0/0/0 |
| meshes | D3D12 | 107 KB, 3/0/0 | 419 KB, 29/29/29 | 1.7 MB, 104/100/100 |

The full table (p95, max, spread) for every result is in `eng/frame-baseline.json`, and the lane writes it as Markdown to `artifacts/frame-bench/results.md`.

### Findings

These are things the first baseline shows that are not fixed by this ticket. Each is recorded as a budget with its reason, and each should be its own ticket.

- **ECS chunk churn.** `World.AppendRow` allocates a new Chunk object each time a transient archetype's only chunk empties and fills again. A replacement (Create, three Adds and a Destroy) does this three times, about 240 bytes for each replaced Entity. A frame that replaces nothing allocates exactly zero. Keeping an emptied chunk of an archetype for reuse would remove it.
- **Physics 2D lumps.** The step allocates in lumps, not every frame: nothing at 250 and 1,000 bodies after a long warm-up, and at 4,000 bodies a few frames of up to 2.4 MiB. The performance pass (showcase-demos/12) found these are the amortised growth of the engine's pools (contacts, constraints, pairs) to their high-water marks while the pile settles, not garbage: after the warm-up a step allocates not one byte, in the engine and in the Scene, and a Case in the Physics2D suite holds it there. The lumps remain because the pools grow on demand; the Scene no longer builds the engine's contact list, which took a part of them (about 4 KB each frame of the 30 to 40 KB mean at 4,000 bodies) but not the largest frame. The largest frame is what causes a collection, so the budget is on it.
- **Per-frame constants.** Every GPU frame allocates 2 to 3 KB on Vulkan and 4 to 8 KB on Direct3D 12 whatever the count: the frame request, the Command Encoder, per-pass lists, and on Direct3D 12 descriptor and barrier bookkeeping.
- **Direct3D 12 mesh draws allocate per draw.** About 215 bytes for each mesh draw each frame, which at 8,000 instances forces about 100 collections of every generation in 300 frames. The Vulkan Backend does not. This is a defect in the Direct3D 12 Backend's per-draw path and its budget is meant to go to Vulkan's when it is fixed.
- **Direct3D 12 particles have a long tail.** The median is 0.11 to 0.16 ms but p95 and p99 are 14 to 16 ms at all three counts on Direct3D 12, so more than one frame in twenty takes about 15 ms; Vulkan does not. The cause is not isolated and the size of the stall at about one 60 Hz period is only a hint.

## Noise

The harness repeats each result five times on a fresh scene and reports the spread of the five medians, `(max - min) / median`, and of the five p99s. On this baseline the median spread had a median of 34 percent, ran from 0.5 percent (particles on Vulkan at 65,536) to 444 percent (meshes on Vulkan at 500), and only 5 of the 24 results were inside the 25 percent threshold. An earlier full run the same day, with less going on, had a median spread of 17 percent with 17 of 24 inside it. So the spread follows the load of the machine more than the scenes: on a busy shared machine a change smaller than about a third cannot be told from noise, and p99 and max are dominated by whatever else was scheduled. The harness lists a result over the threshold as noisy, and a regression alert needs the change to exceed the earlier run's own spread, so a noisy baseline hides small regressions rather than raising false alarms. The 25 percent threshold is expected to tighten once the nightly runner's history shows how quiet that machine is.

## Not measured

The harness lists these in every result, and they stay open until someone runs it there:

- Windows arm64, Linux x64, Linux arm64 and macOS arm64: no run of this harness has been made on them. The Linux GPU path (lavapipe) in particular is not verified, and the driver version is read from the Windows registry only, so it is `unknown` elsewhere.
- GPU time: there are no timestamp queries, so a GPU-bound scene's frame time is the CPU's wait for the GPU.
- Presentation: the scenes draw into an offscreen target and never present, so swapchain, compositor and vertical-sync time is not in any number.
- The browser (WebGPU and the browser's frame pacing) and Mono WebAssembly: the browser hosts run the portable Cases only.
- NativeAOT: the harness runs on CoreCLR because it compiles WGSL at run time; NativeAOT timings of the ECS and Physics 2D scenes are not measured.
