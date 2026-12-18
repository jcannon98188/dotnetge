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

With `DOTNETGE_FRAME_SPLIT=1` set, the `physics2d` scene prints, when each count's scene is disposed, the median and mean time of each phase of the last 300 frames of a step (and the bytes each phase allocated, mean and largest), with the engine's phase timers on (`tests/DotNetGE.FrameBench` sees them through `StepProfile2D`, an internal opt-in profile that costs one flag test a phase when off). The GPU scenes print the split described under "The renderer performance pass". The split is a profiling aid and not a result: the timers add about 25 clock reads to a step, and nothing in it is compared or stored.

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
| ecs (re-recorded, see below) | cpu | 0.046 (0.054) | 0.480 (1.067) | 2.484 (5.558) |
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
| ecs (re-recorded, see below) | cpu | 0 B, 0/0/0 | 0 B, 0/0/0 | 0 B, 0/0/0 |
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

- **Physics 2D lumps (fixed by showcase-demos/17, see "The Physics 2D profile and pool pre-sizing"; what follows is what the first baseline and ticket 12 found).** The step allocates in lumps, not every frame: nothing at 250 and 1,000 bodies after a long warm-up, and at 4,000 bodies a few frames of up to 2.4 MiB. The performance pass (showcase-demos/12) found these are the amortised growth of the engine's pools (contacts, constraints, pairs) to their high-water marks while the pile settles, not garbage: after the warm-up a step allocates not one byte, in the engine and in the Scene, and a Case in the Physics2D suite holds it there. The lumps remain because the pools grow on demand; the Scene no longer builds the engine's contact list, which took a part of them (about 4 KB each frame of the 30 to 40 KB mean at 4,000 bodies) but not the largest frame. The largest frame is what causes a collection, so the budget is on it.
- **ECS chunk churn (fixed by showcase-demos/10, see "The ECS performance pass").** `World.AppendRow` allocated a new Chunk object each time a transient archetype's only chunk emptied and filled again. A replacement (Create, three Adds and a Destroy) did this three times, about 240 bytes for each replaced Entity.
- **Per-frame constants.** Every GPU frame allocates 2 to 3 KB on Vulkan whatever the count: the frame request, the Command Encoder, per-pass lists. On Direct3D 12 the first baseline had 4 to 8 KB, with descriptor and barrier bookkeeping made new every frame (fixed by showcase-demos/16, see "The Direct3D 12 allocation pass": now 1.1 to 2.1 KB, at or below Vulkan's). What is left is allocated above the Backend, on both.
- **Direct3D 12 mesh draws allocate per draw (fixed by showcase-demos/16).** About 215 bytes for each mesh draw each frame, which at 8,000 instances forced about 100 collections of every generation in 300 frames, because every Command Encoder recorded into a new list that grew by doubling. The Command Encoders now record into pooled storage and the cost does not grow with the draws.
- **Direct3D 12 particles have a long tail (fixed by showcase-demos/11, see "The renderer performance pass").** The median is 0.11 to 0.16 ms but p95 and p99 were 14 to 16 ms at all three counts on Direct3D 12, so more than one frame in twenty took about 15 ms; Vulkan did not. The cause was the Backend's wait for the fence, which slept one timer tick; it now blocks on the fence and the tail is gone.

## The ECS performance pass

showcase-demos/10 profiled `src/Core` against the `ecs` scene and a few micro-scenes of its own (a Move System over 10,000 to 400,000 Entities, a System that replaces Entities through a Command Buffer, and a bare Create / Add x3 / Destroy loop). All timings below were taken under load on the shared development machine described above, in Release, with the before and after builds run back to back and alternated (before, after, after, before, ...) so a drifting load does not favour one side.

**What the profile showed.**

- Query iteration is linear and bandwidth-bound: the Move System costs about 0.73 ns per Entity and a System over no Entities costs about 0.2 microseconds, so there is no fixed per-System or per-archetype overhead worth removing. Nothing in the generated System loop or the scheduler was changed.
- All of the frame time that the replacements cost, and all of the allocation, was structural churn. A transient archetype's only chunk empties and refills three times per replacement, and each time the World allocated a Chunk object (a versions array and the object itself) and cleared a whole 16 KB block that was already zero.
- Two enumerators were allocated per System per frame by `SystemBatch.BumpWrites` and `Matches` (`foreach` over a read-only list) in an unoptimised build. A tier-1 JIT elides them, so the first baseline did not see them, but they are real in Debug and AOT-style builds and the allocation Case would fail on them.

**What changed.** An archetype keeps the one chunk it emptied last as a spare (its block is all zero and its Change Versions are stamped again on reuse), so a refill takes the spare instead of allocating; a block returned to the World's free list is already zero, so renting it does not clear it again (a new block from the allocator is still cleared). An archetype caches the one Component it last added and the one it last removed together with where that led. The Systems' read and write Component lists are plain arrays walked by index. Snapshots, hashes and queries see only `Archetype.Chunks`, and the spare is not in it, so no Snapshot, World hash or Recording changes (ADR 0041).

**Before and after** (median frame time of the `ecs` scene, the harness' own repeat medians; six alternating runs of each build, each run five repeats of 300 frames):

| Count | Before median (range of the six runs) | After median (range of the six runs) | After / before | Allocation per frame |
| --- | --- | --- | ---: | --- |
| 10,000 | 0.108 ms (0.105 to 0.108) | 0.046 ms (0.043 to 0.049) | 0.43 | 24 KB to 0 B |
| 100,000 | 1.20 ms (1.08 to 1.86) | 0.480 ms (0.443 to 0.782) | 0.40 | 240 KB to 0 B |
| 400,000 | 4.97 ms (4.82 to 5.17) | 2.48 ms (2.32 to 3.16) | 0.50 | 960 KB to 0 B |

At every count the slowest run of the new build is faster than the fastest run of the old one, so the change is well outside the measured noise (the spread of six runs was 3 to 64 percent before and 13 to 71 percent after, the large values being single runs disturbed by other work on the machine, which is why the median of the runs is reported and not a mean). The harness' own state hash cannot be compared between builds: it is taken after a number of frames that depends on the warm-up time, so it differs between two runs of the same build. Determinism is shown by the Cases instead (Snapshots, World hashes, Recordings and the Equivalence Harness all pass without re-recording).

Micro-scenes (same method, median of nine repeats, alternated): a bare Create / Add x3 / Destroy loop went from 3.22 ms (spread 1.4 percent) to 0.76 ms (spread 4.1 percent) per 4,000 Entities, which is what the replacement scene gained.

**Re-recorded.** Only the `ecs` scene of `eng/frame-baseline.json` was re-recorded (for each count, the run whose median was the median of six runs of the new build), because its numbers are the ones this change moved; the other scenes, the top-level commit and the load note are untouched, so the baseline's header still describes the other scenes' run. The `ecs` budget in `eng/frame-bench.json` was removed with the allocation it excused, so the default budget of zero bytes now applies, and `The_ECS_scene_allocates_nothing_in_a_frame_that_replaces_entities` asserts it in an unoptimised build too.

**Tried and reverted, because they did not help beyond the noise.**

- A reference scan in the Command Buffer's descriptor-slot lookup in front of the dictionary: after / before 0.98 to 0.99, inside the spread.
- A manual loop in place of `Array.Fill` when a chunk's Change Versions are stamped: about 3 percent faster on the median with spreads of 2.7 and 5.5 percent, which the harness cannot tell from noise.
- Kept although marginal: the one-entry cache of the last Component added or removed. Measured alone against the same build without it, the bare structural-change loop was about 8 percent faster (0.80 to 0.735 ms per 4,000 Entities, repeated), just outside that loop's own 3 to 5 percent spread, and the frame-level scenes showed nothing beyond their noise. It costs four fields and is on every structural change; if it is judged not worth that, it can be removed without touching the gain above, which is the spare chunk and the skipped clear.

**Not attempted.** What remains of a replacement, about 185 ns, is five row appends and removals plus recording and applying the commands. Applying a Create followed by its Adds as one move would save most of it, but it changes how many Change Versions a replacement consumes, which changes the numbers a Recording of a `Changed` filter sees, so it needs its own decision and is a follow-up. A bounds-check-free generated loop (`MemoryMarshal` and `Unsafe.Add`) was not tried: the loop is bandwidth-bound at about 0.7 ns per Entity, which leaves no room that the harness could resolve on a shared machine. Snapshot and World-hash cost were not profiled, because the baseline has no scene that takes them.

## The renderer performance pass

showcase-demos/11 profiled the sprite, particle and mesh renderers and the Direct3D 12 Backend's frame pacing. Every timing below was **taken under load** on the shared development machine (another implementer was building and testing throughout), on the real GPU, in Release. Each pair of builds, before and after, was run alternately for five rounds in the same sitting, and a figure is the median of the rounds' medians with the range of the rounds beside it. A change is claimed only where the two ranges do not overlap.

**The baseline was re-recorded first.** The first baseline above was taken before 3D instancing and tone mapping, so its mesh numbers no longer described the renderer. `eng/frame-baseline.json` was re-recorded on the tip before any change, as its own commit, and again at the end; only the sprites, particles and meshes rows differ, and the ecs and physics2d rows belong to their own tickets and are untouched.

**Where the time goes.** With `DOTNETGE_FRAME_SPLIT=1` the GPU scenes print the median of three parts of a frame: the record (the scene's motion code, the renderer's batching and the recording of the Command Encoder), the submit, and the end of the frame (the wait for the previous Frame). The split showed the sprite and mesh scenes at 8,000 meshes and 50,000 sprites to be CPU-bound in the batchers (sort, cull, copy of the quads), and the particle scenes to be GPU-bound: their CPU side is a few tens of microseconds and the rest of the frame is the wait. The split is a profiling aid, not a result; the harness has no timestamp queries, so the GPU's own time is still not measured.

| Change | Targets | Before | After | Spread of the rounds |
| --- | --- | --- | --- | --- |
| 2D batcher: items that compare themselves, three-row culling, no second copy of the quads | sprites at 2,000 / 10,000 / 50,000 on Vulkan | 0.277 / 1.360 / 8.429 ms | 0.244 / 1.177 / 7.307 ms | ranges separate; about 13 percent |
| The same on Direct3D 12 | sprites, same counts | 0.281 / 1.341 / 8.356 ms | 0.251 / 1.164 / 7.189 ms | ranges separate; about 13 percent |
| 3D batcher: one 64-bit sort key per draw, one cull matrix per mesh, draws made in the array they are sorted in | meshes at 500 / 2,000 / 8,000 on Vulkan | 0.149 / 0.514 / 2.032 ms | 0.128 / 0.423 / 1.645 ms | ranges separate; 14 to 19 percent |
| The same on Direct3D 12 | meshes, same counts | 0.162 / 0.514 / 2.008 ms | 0.140 / 0.420 / 1.624 ms | ranges separate; 14 to 19 percent |
| Direct3D 12 fence wait blocks instead of `Thread.Sleep(1)` | particles at 65,536 on Direct3D 12, p95 / p99 | 15.846 / 23.477 ms | 0.155 / 0.177 ms | before [14.802..15.973] / [16.751..26.232]; after [0.151..0.205] / [0.159..0.862] |

**The pacing finding.** `D3D12Backend.WaitFence` spun 200 times and then called `Thread.Sleep(1)`, which on Windows sleeps until the next timer tick, up to 15.6 ms, whatever the fence's state. It showed as a p95 and p99 of 15 to 16 ms in every GPU-bound Direct3D 12 scene with no collections, while Vulkan, which blocks in `vkWaitForFences`, had a p99 under 1 ms. The wait now spins 200 times with `Sleep(0)` and then blocks in the kernel with `SetEventOnCompletion(fence, value, null)`, which returns when the GPU signals. The particles scene's median moved from 0.109 to 0.146 ms at 65,536; the old wait was bursty (a few long sleeps among many fast frames), so the median understated its mean cost, and the harness reports no mean, so a gain in throughput is inferred from the tail and not measured. An event-based wait (`SetEventOnCompletion` with an event and `WaitForSingleObject`) was tried first and was slower than blocking on the null handle. A Case in the Direct3D 12 tests (it needs the real device) asserts that a wait for an unfinished Frame blocked on the fence (a counter, `FenceBlockedWaits`, bumped only on the kernel wait). It sets the Backend's internal `SpinsBeforeBlocking` to 0, so the wait goes straight to the fence however fast the GPU is; with the spin of 200 it passed only when the GPU outlasted the spin, and failed on a busy machine (showcase-demos/19). What it proves: the path after the spin is the kernel fence wait and not a sleep loop (restoring `Thread.Sleep(1)` there fails it). What it does not prove: that the wait is fast (the p95 and p99 above do), that the spin is any particular length, or that a wait ever really outlasted the GPU, because the counter also rises when the GPU had already finished.

**Particles that wait for their pipelines.** `ParticleRenderer` lost a burst an Emitter spawned before a browser had made the renderer's pipelines, because the Update System advanced the Emitters while the step was refused. `Device.IsPipelineReady` and `ParticleRenderer.IsReady` now let the Update System wait, and a Case over the null Backend with a delayed pipeline holds it. This is a correctness fix found by this ticket's leads and not a speed-up. It was not run in a browser.

**Behaviour that moved with the speed-ups.** The mesh batcher's sort key is a single number, so two draws whose depth is the same sort in the order they were made (the last part of the key is how many draws were made before), a depth of zero is the same either way round, and a depth that is not a number comes before every other (no Case holds those two edges; the ordering Oracles pass); the sprite and mesh cull multiply by the matrix's rows and so round slightly differently from the old whole-matrix product at an edge. No golden or Recording changed. The Image goldens, the Recordings and the Oracles pass without a tolerance changed or a re-record; the only re-recorded file is the frame baseline. No Case fails on the old code for the pure speed-ups, because the old code gave the same pixels; the evidence for them is the measurements above.

**Reviewed and left alone.** The transient texture pool (a linear lookup over a handful of entries, reused and evicted after eight frames) and the shared camera ordering (an insertion sort over a few cameras) do not appear in the split of any scene, so there was nothing for the harness to resolve and nothing was changed. The allocation budgets in `eng/frame-bench.json` are on allocation only and were not tightened. The Direct3D 12 mesh path's per-draw allocation is its own ticket (showcase-demos/16), and the per-frame constants of 2 to 8 KB are unchanged. After the fence wait changed, the meshes scene on Direct3D 12 allocates 7,498 to 7,594 B a frame where the first re-record had 4,458; the cause was not isolated and it is inside the budget.

**Not measured.**
- Browser WebGPU Command Stream replay cost: the harness has no WebGPU frame-time path (the browser hosts run the portable Cases only), so the cost of replaying a Command Stream in a browser is not measured by this pass.
- Particle upload skipping (not re-uploading an unchanged buffer): the particle scenes are GPU-bound, so the harness cannot resolve a CPU gain, and it was not made.
- The mesh object-buffer write and normal matrices, and the instance-slot lookups: they appear in the split of the 8,000-mesh scene and are the next CPU cost there; not done.
- GPU time, for the reason in "Not measured" below.

## The sprite batcher CPU pass

showcase-demos/18 took the sprite renderer's CPU cost to 50,000 and 10,000 sprites. The aim was 50,000 sprites at or under 3 ms and 10,000 at or under 0.6 ms, median, on both Backends; the sections below say which was met. Every timing was **taken under load**: the machine is shared by up to four implementers building, testing and running benchmarks at once, on the real GPU, in Release. A figure is the median of five rounds' medians with the range of the rounds in brackets, and a change is claimed only where the ranges of two builds, run alternately in the same sitting, do not overlap.

**Where the time goes, before any change.** `DOTNETGE_FRAME_SPLIT=1` makes the sprite scene time the parts of a frame (a profiling aid: in this mode the scene also runs the Gather below each frame, so the split run's frame medians are higher than a normal run's): the scene's own motion, then the three phases of `SpriteBatcher.BuildAppending` (cull: the visibility test and the quad of each shown sprite; sort: the drawing order; emit: the quads copied in that order and counted into batches), then the upload of the quads, with `Record call` the whole of `SpriteRenderer.Record` (these four plus the recording of the Command Encoder). `Gather over a World` is `SpriteSystems.Gather` over a World of the same sprites, which the `sprites` scene does not run (it hands the renderer ready candidates), so it is measured beside the frame and is not in the `Record call`. The wait for the previous frame and the submit are the harness's `end frame` and `submit` rows: 0.07 to 0.15 ms and 0.001 ms at 50,000, so the sprite scene is CPU-bound and the GPU wait is not a part worth working on. Five rounds, both Backends, milliseconds, medians of the rounds' medians:

| Part | 2,000 Vulkan | 10,000 Vulkan | 50,000 Vulkan | 10,000 D3D12 | 50,000 D3D12 |
| --- | --- | --- | --- | --- | --- |
| Scene update (harness) | 0.017 | 0.106 [0.094..0.152] | 0.828 [0.581..2.127] | 0.109 [0.090..0.359] | 0.806 [0.614..0.967] |
| Gather over a World | 0.039 | 0.231 [0.209..0.296] | 1.681 [1.376..3.642] | 0.243 [0.204..0.591] | 1.650 [1.391..1.916] |
| Cull | 0.057 | 0.292 [0.286..0.309] | 1.653 [1.525..3.725] | 0.297 [0.288..0.595] | 1.643 [1.537..1.805] |
| Sort | 0.096 | 0.546 [0.536..0.554] | 3.168 [3.086..5.920] | 0.547 [0.540..0.824] | 3.164 [3.128..3.209] |
| Emit | 0.032 | 0.182 [0.167..0.218] | 2.141 [1.692..7.487] | 0.178 [0.165..0.864] | 2.130 [1.682..2.422] |
| Upload | 0.014 | 0.072 [0.063..0.096] | 0.588 [0.467..1.201] | 0.069 [0.048..0.210] | 0.586 [0.466..0.691] |
| Record call (whole) | 0.211 | 1.115 [1.071..1.215] | 7.631 [6.884..18.959] | 1.096 [1.056..2.626] | 7.545 [6.860..8.228] |

At 50,000 the sort is 42 percent of the record call, the cull 22, the emit 28 and the upload 8 (the recording of the Command Encoder is the few hundredths of a millisecond left). The split run's own frame medians (they include the Gather this section adds) were 1.526 and 1.503 ms at 10,000 and 10.558 and 10.451 ms at 50,000. The record of one frame is the whole of the cost the aim is about, so reaching 3 ms at 50,000 means taking about 7.6 ms down to under about 2.3 ms (the scene update is 0.8 ms of the 3 ms), a factor of 3.4, and 0.6 ms at 10,000 means a factor of 1.9 off 1.1 ms.

**What was changed, part by part.** Each row names the part it targets and gives the before and after of that part, in the split run, with the range of the alternating rounds beside it. The first two rows are the changes kept; the last three are attempts that were not beyond noise and are not in the code.

| Change | Targets | Before | After | Spread of the rounds |
| --- | --- | --- | --- | --- |
| Sort: one 64-bit key (sort layer, then depth far to near) per sprite, a stable least-significant-digit radix sort over the digits that vary, an already-sorted check and an insertion sort for 32 or fewer, replacing `Array.Sort` over items that compare themselves | sort at 10,000 / 50,000 on Vulkan | 0.549 / 3.206 ms | 0.085 / 0.500 ms | [0.537..0.604] / [3.127..3.358] before, [0.082..0.090] / [0.469..0.615] after; separate |
| Emit: quads staged in cull order and copied once in drawing order, batches kept as an open run over integer page ids, not a lookup per sprite | emit at 10,000 / 50,000 on Vulkan | 0.203 / 2.302 ms | 0.092 / 1.213 ms | [0.174..0.298] / [2.037..2.849] before, [0.085..0.116] / [0.981..1.605] after; separate |
| The two above, on Direct3D 12 | sort and emit at 50,000 | 3.216 / 2.363 ms | 0.537 / 1.403 ms | sort [3.078..3.502] to [0.463..0.657], separate; emit [1.664..3.411] to [1.020..1.700], overlapping at the edge, medians 41 percent apart |
| Cull: a cache of each Asset's quad (64 entries, found by the Asset's identity, cleared at the start of each build) and a four-corner test over `Vector128` that does the six plane comparisons for a corner at once | cull at 50,000 on Vulkan, then the other rows | 1.585 [1.521..2.366] ms | 1.202 [1.179..1.253] ms | seven rounds, separate on Vulkan at 50,000; on Direct3D 12 at 50,000 1.581 to 1.262 ms (overlapping at the edge, [1.518..2.185] and [1.186..1.552]); 10,000 on both Backends 0.300 to 0.223 and 0.288 to 0.215 ms (overlapping at the edge); the medians moved the same way, about 20 to 25 percent, in all six rows |
| Not kept: the emit copy loop with the output array and the counts held in locals | emit at 50,000 | 0.965 [0.778..3.607] ms | 1.028 [0.741..1.336] ms | the ranges contain each other; committed and then reverted in its own commit |
| Not kept: reuse of the last Asset lookup and writing candidates into the list's own array in the Gather; reading the matrix rows as vectors in the cull | Gather and cull at 50,000 | Gather about 1.4 ms; cull 1.297 [1.192..2.308] ms | cull 1.271 [1.144..1.414] ms, Gather no different | alternating rounds of the two builds (after2 and after4) showed no difference beyond their own ranges; the changes were dropped before they were committed |

**Result, both Backends, no split.** The frame median (the scene's own motion, the batcher, the upload and the recording; not the Gather, which only the split run adds), `before` the first commit of this ticket and `after` the last, five rounds, alternating builds, milliseconds, median of the rounds' medians with the range of the rounds' medians:

| Sprites | Vulkan before | Vulkan after | Direct3D 12 before | Direct3D 12 after |
| --- | --- | --- | --- | --- |
| 2,000 | 0.245 [0.243..0.253] | 0.131 [0.126..0.134] | 0.250 [0.248..0.470] | 0.139 [0.137..0.144] |
| 10,000 | 1.189 [1.179..1.235] | 0.569 [0.557..0.594] | 1.196 [1.168..2.216] | 0.533 [0.527..0.548] |
| 50,000 | 7.460 [7.240..7.876] | 3.446 [3.129..3.583] | 7.386 [7.245..10.957] | 3.547 [3.170..4.244] |

Every row's ranges separate, and the frame takes 47 to 55 percent less time (2.1 to 2.2 times as fast at 10,000 and 50,000).

**Which target was met.** The 10,000-sprite aim of 0.6 ms or less was met on both Backends (0.569 and 0.533 ms, and the worst round's median, 0.594 and 0.548 ms, is also under). The 50,000-sprite aim of 3 ms or less was **not met**: the medians are 3.446 ms on Vulkan and 3.547 ms on Direct3D 12, about 15 to 18 percent over, and only the best rounds reach it (3.129 and 3.170 ms, still over). A later pair of five-round runs of the final code, taken when the machine was quieter (still not idle), gave 3.097 [3.064..3.235] ms on Vulkan and 3.160 [3.100..3.266] ms on Direct3D 12 at 50,000, and 0.548 and 0.526 ms at 10,000; the last build of this ticket (below) gave 3.068 [3.039..3.092] and 3.111 [3.091..3.130] ms at 50,000. Every round's median was over 3 ms, so the aim is missed by about 2 to 6 percent on a quiet machine and 15 to 18 percent on a busy one.

**One more change, found by the WebAssembly lane.** The first version of the batcher gave each distinct image's page a number through a `Dictionary` keyed on a struct; on the Mono WebAssembly runtime that allocated 112 bytes for each distinct image of a build (the Case that holds a steady-state build to zero bytes failed there with 2,400 bytes over 50 builds, and the Case passed on CoreCLR). The lookup is now a scan of the pages numbered so far, which runs once per distinct image (the quad cache) and allocates nothing on any runtime. It makes no difference to the timings (before and after, five rounds: 50,000 sprites 3.097 [3.064..3.235] and 3.068 [3.039..3.092] ms on Vulkan, 3.160 and 3.111 ms on Direct3D 12; 10,000 sprites 0.548 and 0.550, 0.526 and 0.528 ms).

**Where the 50,000 frame goes now.** The last seven-round split on Vulkan, in milliseconds: scene update 0.62, cull 1.20, sort 0.47, emit 0.94, upload 0.41, which is about 3.6 in the split run. Against the first table the sort fell by 85 percent, the emit by 56, the cull by 27, and the upload from 0.59 to 0.41 ms with no change made to it (the ranges overlap at the edge, and the likelier causes are the load at the time and a warmer cache; it is not claimed). The Gather over a World, which the sprite scene does not run, was not changed and is about 1.4 ms at 50,000.

**Behaviour.** The drawing order is the one the contract gives: sort layer, then depth far to near, then Entity, then the order the candidates came in. Edges the new key had to keep: a depth that is not a number is the smallest distance and so draws last in its layer, a depth of minus zero equals plus zero, and sprites equal in all four keep their input order (the sort is stable). The Cases in `SpriteOrderingCases` hold these against an independent ordering written with a comparer, over every size the sort has a path for (0 and 1, the insertion sort up to 32, the radix sort from 33, and sizes up to 70,000), for equal depth, many sprites on one layer, an already-sorted input and a reversed one, and for batches that split where the page changes in drawing order. They pass on the code before this ticket as well (checked for the not-a-number Case and the allocation Case), because the order did not change; so the evidence that the new sort is right is the independent ordering and a mutation check (making the sort wrongly believe the Entities ascend failed five Cases), and the evidence for the speed-up is the measurements above. The cull is held against a corner-by-corner test of the six planes in clip space with a margin of 1e-3 (a sprite wholly beyond a plane by more than the margin is never drawn, one that reaches into the view by more than it is never left out); the Case does not hold the cull to the bit at an exact edge, and the vector test does the same multiplications and additions in the same order as before, so no Image golden or Recording moved, and none was re-recorded.

**Allocation.** The sprite scene's allocation is 1,992.5 B a frame on Vulkan before and after (the steady-state build itself allocates nothing, which a new Case holds by measuring a build with `GC.GetAllocatedBytesForCurrentThread` after a warm-up); the budget for Vulkan sprites in `eng/frame-bench.json` was tightened from 4,096 to 3,072 B. The Direct3D 12 sprite row (4,240.5 B a frame in the runs above, which came from the Direct3D 12 Backend itself) was not touched by this ticket, because that Backend is another ticket's (showcase-demos/16, below); after the two were merged the Direct3D 12 sprite scene allocates 1,097.6 B a frame in the recorded baseline, and its budget is that ticket's.

**Baseline.** The sprites rows of `eng/frame-baseline.json` were re-recorded as their own commit, after this ticket was merged with the Direct3D 12 allocation pass (the Direct3D 12 rows are the ones that merge changed): Vulkan 0.131 / 0.551 / 3.211 ms and Direct3D 12 0.136 / 0.527 / 3.106 ms at 2,000 / 10,000 / 50,000, taken under load but a quieter one than the runs above, with median spreads of 2 to 6 percent except Vulkan at 2,000 sprites (51 percent; 122 percent in a second run, so the row is over the 25 percent threshold whichever is kept). A second run of the same code agreed within 3 percent at 10,000 and 50,000 sprites (Vulkan 0.561 / 3.130 ms, Direct3D 12 0.524 / 3.107 ms). The two earlier recordings of this ticket, before that merge, are not kept. The other scenes, the commit and the rest of the load note are untouched.

**Not attempted.**
- A 96-byte instance: `SpriteInstance` is 112 B and the shaders ship precompiled for it, so a smaller instance changes the Vulkan, Direct3D 12 and WebGPU shaders and the Command Stream together; the saving would be in emit and upload, about 14 percent of the bytes.
- 12-bit radix digits, to save a pass at 50,000: not tried; the sort is 0.47 ms of 3.4.
- Culling in parallel, or without the staging copy (the quads are written once in cull order, and copied once in drawing order): a larger change to the batcher's shape.
- The upload: it is one `Queue.WriteBuffer` of the instances, which is the cost of the RHI's copy, and not part of the batcher.
- A prefetch in the emit copy, which `Unsafe` would allow, was not tried.
- GPU time, for the reason in "Not measured" below.

## The Direct3D 12 allocation pass

showcase-demos/16 took the Direct3D 12 Backend's per-frame allocation, which the first baseline had found as 215 bytes for each mesh draw and 4 to 8 KB for every frame. Every timing below was **taken under load**: the machine was shared with up to four other implementers, who were building, testing and, for part of the sitting, running their own frame benches on the same GPU. The numbers are for the same RTX 2060 SUPER, in Release.

**The cause, named before any change.** `DOTNETGE_FRAME_ALLOC=1` (see `tests/DotNetGE.FrameBench/README.md`) prints the types the runtime's allocation-tick events name. On the tip the largest by far was `Cmd[]`, the array behind each Command Encoder's `List<Cmd>`: an encoder made a new list for every Frame and filled it by doubling, and a command is a struct of about 112 bytes, so recording N commands allocated about 2 x 112 x N bytes in arrays that the large object heap holds from 85,000 bytes on. Next in the profile were the translator and its per-pass and per-bind objects, the Frame record and its lists, the queued writes (a class each), the bind group bookkeeping (an object and an array for each `SetBindGroup`), the array for a pass's clear colours and the LINQ in bind group and bind group layout creation. The mesh scene's 7.5 KB a frame was these, and not per-draw growth: since the instanced draws of ADR 0037 the scene records a handful of commands, which is why its allocation was flat from 500 to 8,000 instances on the tip. The per-draw growth was still in the Backend for any frame of many draws, and is what the new test records.

**What changed** is ADR 0042: command storage rented from a pool and handed back after the Frame is translated, a translator, Frame record, bind group objects and barrier lists kept from one Frame to the next, queued writes as structs, and no LINQ on the creation path. No command, barrier or pixel changed.

**Allocation per frame** (D3D12, 6,000 frames, profile off; the same before and after at every count of a scene):

| Scene | Before | After | Vulkan, same sitting |
| --- | ---: | ---: | ---: |
| meshes | 7,497 B | 1,920 B | 2,984 to 3,002 B |
| sprites | 4,304 B | 1,160 B | not run this sitting (2.0 KB in the first baseline) |
| particles | 8,321 B | 2,080 B | 3,264 B |

The lane's own 300-frame runs of the new build read 2,018, 1,098 and 2,082 B, and `eng/frame-baseline.json` carries those. The sampled profile of the new build names only `List<BindGroupLayoutEntry>` (built by the RHI's binding state on every Backend) and `List<IBackendEncoder>` (the Graphics Service), at about 50 to 140 B a frame each; no Direct3D 12 type is left in it. What is left is allocated above the Backend and is not Direct3D 12's.

**Collections.** In the lane's runs (300 frames, five repeats) every D3D12 scene at every count has zero gen0, gen1 and gen2 collections. In the 6,000-frame runs gen2 is zero before and after, and the new build has at most one gen0-or-gen1 collection a run (meshes at 500 and 8,000 counted a gen1 in at least one of four runs; the sampled profile shows it is a small-object-heap collection after about 11 MB of the 1.9 KB a frame, not a large-object one), which is what the 2 KB a frame left over costs on any Backend: the Vulkan Backend's 6,000-frame runs counted two gen0 and one gen1 collection for meshes. The old build counted three to five gen0 collections and up to one gen1 in the same runs (meshes 5/1/0, sprites 3/1/0, particles 5/0/0); the gen1 and gen2 storm of the old per-draw cost does not show in them, because the instanced scene does not record enough commands to cause it. **The exception to "zero", stated:** a 6,000-frame run can see one gen1 collection from the 2 KB a frame that the layers above the Backend allocate.

**The test that fails without the change.** `FrameAllocationTests` in `tests/DotNetGE.Rhi.D3D12.Tests` records 8 and then 6,000 buffer-copy commands in a Frame on the real Backend, 40 Frames to warm up and 200 measured, and asserts that 6,000 commands allocate no more than 8 plus 4 KiB and cost no gen1 or gen2 collection. On the old Backend it failed with 1,704,921 B a Frame against 2,448 B, and 100 gen1 and 100 gen2 collections in 200 Frames (about 284 B for each command); on the new one it passes. It needs the real device, like the fence test, and is skipped where there is none.

**Before and after frame times** (`DOTNETGE_IMAGE_ADAPTER=hardware`, 3 repeats of 6,000 frames per run, four runs of each build alternated before, after, after, before, ...; the median of the runs' medians with their range, ms):

| Scene | Count | Before | After |
| --- | ---: | --- | --- |
| meshes | 500 | 0.144 (0.139 to 0.248) | 0.150 (0.139 to 0.164) |
| meshes | 2,000 | 0.424 (0.414 to 0.806) | 0.422 (0.413 to 0.450) |
| meshes | 8,000 | 1.714 (1.599 to 2.219) | 1.772 (1.662 to 1.869) |
| sprites | 2,000 | 0.263 (0.253 to 0.268) | 0.260 (0.248 to 0.263) |
| sprites | 10,000 | 1.232 (1.213 to 1.418) | 1.286 (1.204 to 1.412) |
| sprites | 50,000 | 7.776 (7.636 to 9.187) | 8.895 (8.470 to 9.251) |
| particles | 4,096 | 0.051 (0.050 to 0.070) | 0.054 (0.050 to 0.072) |
| particles | 16,384 | 0.053 (0.050 to 0.058) | 0.051 (0.051 to 0.054) |
| particles | 65,536 | 0.147 (0.146 to 0.147) | 0.144 (0.143 to 0.151) |

**No frame-time change is claimed.** Every pair of ranges overlaps, and the sprites at 50,000, where the after median is higher, is CPU-bound in the batcher that this change did not touch; a few kilobytes of garbage a frame was never a visible part of a 0.05 to 9 ms frame. The harness reports medians and percentiles, so a mean, which a tail moves, was measured separately with `DOTNETGE_FRAME_SPLIT=1` (which now prints it): over four alternated runs the mean frame was 0.206 to 0.212 ms after and 0.185 to 0.239 ms before at 500 meshes, 0.423 to 0.463 and 0.439 to 0.520 at 2,000, 1.607 to 1.912 and 1.626 to 1.833 at 8,000, and for particles 0.070 to 0.075 and 0.079 to 0.084 at 4,096, 0.052 to 0.057 and 0.055 to 0.074 at 16,384, 0.148 to 0.149 and 0.148 to 0.206 at 65,536: no slower, and the ranges overlap.

**Tails move with the sitting, not the build.** In the first alternated runs the particles scene's p95 and p99 were 0.6 to 0.9 ms after and under 0.2 ms before, which looked like a regression from the fence-wait fix of the pass above. Run again in alternation, both builds had the same 0.55 to 0.87 ms p95 at 16,384 and 65,536 in the middle rounds and neither had it in the first, and the Vulkan Backend showed the same tail (p95 0.44 to 0.86 ms) at 6,000 frames in the same sitting. The cause was not isolated; the evidence is that it is symmetrical between the builds and present on Vulkan, which points at the other benches that were using the GPU at the time and at the wait for it (a CPU that arrives at the fence sooner blocks more often), not at this change. The lane's own runs of the new build, three in a row, had a particles p95 of 0.63, 0.06 and 0.06 ms at 4,096.

**Budgets and the baseline.** `eng/frame-bench.json` D3D12 budgets went from 6 KiB, 10 KiB and 8 KiB + 225 B for each instance to 2 KiB, 3 KiB and 3 KiB (sprites, particles, meshes), each with its reason beside it, and the meshes' per-entity term is gone. The D3D12 rows of `eng/frame-baseline.json` were re-recorded (and only those, with a note in its load text) because the old ones are over the new budgets. Image goldens and Recordings were not re-recorded: nothing the Backend translates changed.

**Not done.** The 1.1 to 2.1 KB left a frame is allocated by the Graphics Service and the RHI's binding state (a frame request, an encoder list, a list of layout entries), on Vulkan as well. Pooling them is a change to the engine layers above the Backend and was left. The Backend's pooled blocks hold their high-water mark of commands (trimmed above 131,072 commands a block); the memory held was not measured. The Direct3D 12 Frame is still translated on the thread that ends it, so a scene with enough commands to make the translation the cost (not these scenes) is a separate matter that this pass did not profile.

## The Physics 2D profile and pool pre-sizing

showcase-demos/17 split one Physics Scene step into its phases at 1,000 and 4,000 bodies, then sized the engine's pools so that a step after warm-up grows none, which removed the 2.4 MiB frame and the generation 2 collection the baseline recorded at 4,000 bodies. Every timing below was **taken under load**: the shared development machine (an i9-9900KF, 16 logical processors) was building and testing for other implementers throughout, so the absolute times are higher and noisier than a quiet machine's, and a figure is meant to be compared only with another taken in the same sitting.

**Where a step goes.** The engine's step is cut into 25 phases (`StepPhase2D`), timed with `Stopwatch` while `DOTNETGE_FRAME_SPLIT=1` is set (see "Reproducing it"). The load is the `physics2d` scene: a box of mixed bodies dropped in a grid onto a floor between two walls, sleeping off, a single thread. The window is the last 300 frames of the run. At 4,000 bodies the pile is still falling and spreading in that window, so the broad phase has work; at 1,000 bodies it has landed, so the broad phase has almost nothing to do and the rest is the same contacts solved again every step. Means over those frames, in milliseconds, one run each; the sum of the phases matched the frame's median to within 1.3 percent (7.560 against 7.471 at 4,000), so the timers do not distort the frame much.

| Phase | 1,000 bodies | share | 4,000 bodies | share |
| --- | --- | --- | --- | --- |
| Narrowphase (every awake contact's manifold) | 0.346 | 29 percent | 2.015 | 27 percent |
| SolveConstraints (biased solve, all sub-steps) | 0.264 | 22 percent | 1.098 | 15 percent |
| Relax (solve without bias) | 0.262 | 22 percent | 1.082 | 14 percent |
| BroadPhasePairs (moves query the trees, contacts created) | 0.000 | 0 percent | 0.940 | 12 percent |
| Reconcile (the Scene's Entities against the engine's bodies) | 0.079 | 7 percent | 0.450 | 6 percent |
| PrepareContacts | 0.049 | 4 percent | 0.318 | 4 percent |
| WarmStart | 0.048 | 4 percent | 0.295 | 4 percent |
| TreeRebuild | 0.000 | 0 percent | 0.253 | 3 percent |
| Finalize (transforms, bounds, enlarged flags) | 0.037 | 3 percent | 0.247 | 3 percent |
| PullState (poses back to the Components) | 0.034 | 3 percent | 0.212 | 3 percent |
| EnlargeProxies | 0.000 | 0 percent | 0.187 | 2 percent |
| RestitutionAndStore | 0.012 | 1 percent | 0.126 | 2 percent |
| IntegrateVelocities | 0.021 | 2 percent | 0.107 | 1 percent |
| PushState (Components to the engine) | 0.022 | 2 percent | 0.101 | 1 percent |
| ContactStateChanges, IntegratePositions, Gather, and the phases under 0.01 ms | 0.019 | 2 percent | 0.130 | 2 percent |
| Sum of the phases | 1.193 | | 7.560 | |

At 250 bodies the sum is 0.349 ms, with the same order (Narrowphase 0.081, PrepareContacts 0.066, SolveConstraints 0.067, Relax 0.066). The constraint solver (PrepareContacts, WarmStart, SolveConstraints, Relax and RestitutionAndStore together) is 61, 53 and 39 percent of a step at 250, 1,000 and 4,000 bodies, the narrow phase 23, 29 and 27 percent, the broad phase with its tree work and proxy enlarging 18 percent at 4,000 bodies while the pile forms (nothing at 1,000), and the Scene's own work (Gather, Reconcile, PushState, PullState) 12 and 10 percent at 1,000 and 4,000. With the pools sized, every phase allocated 0 B, on average and in its largest frame, at all three counts.

**Pre-sizing the pools.** The lumps were not garbage: they were the engine's pools (`StructList`, `IdPool`, the broad phase's trees, move and pair sets, the bit sets, the constraint graph's colours, and the wide and overflow constraint arrays that `Solve` re-created by doubling) growing to their high-water marks while the pile formed, which at 4,000 bodies went on for the whole run. `PhysicsWorld2D.Reserve(bodies, shapes, joints)` now sizes them from a stated hint, and `PhysicsScene2D` calls it from `Reconcile` with the number of Bodies, Colliders and Joints it holds, so a Scene needs no setting for it (and no field was added to `PhysicsSettings2D`, so no Recording hash moved). The hint is a ratio, not a measurement of the pile:

| Pool | Hint | Peak measured at 4,000 bodies |
| --- | --- | --- |
| contacts, broad-phase pairs, the pair and move arrays | 4 per body (`PhysicsWorld2D.ContactsPerBody`) | 3.18 contacts and 3.17 pairs per body |
| awake solver set's non-touching contacts | 2 per body | 1.13 per body |
| dynamic tree nodes | 2 per shape and one more (a tree with a leaf per shape) | 2.0 per shape |
| constraint-graph colours 0 to 8, contacts per 100 bodies | 60, 60, 50, 45, 40, 25, 12, 5, 2 | 45, 46, 35, 33, 28, 18, 7, 1, 0 |
| the wide-constraint array | 12 plus the sum over colours of the colour's contacts over the SIMD width, rounded up | |

A world that goes over a ratio grows that pool once, as before, and then stays there. `Reserve` never shrinks a pool, never changes a count, and keeps the free lists and the tree's free chain in the order they had, so sizing changes no step, bit for bit (a Case runs seven recorded scenes unsized, sized before the bodies are created and sized after, and compares every step). It was not applied to the event lists and the contact list, which are sized by what the step produces (the Scene collects no contact list), to the overflow constraints (used only when more than 12 colours are needed), to the bullet list, to the static and kinematic trees, or to the solver sets of sleeping islands, which are made when an island falls asleep. A scene that creates and destroys bodies beyond its first `Reconcile`'s count, and a scene that sleeps and wakes a lot, can still grow a pool once; the Scene asks for a fresh `Reserve` in every `Reconcile`, so it grows only when the count of Bodies grows.

**Before and after.** The unsized and sized builds of the same code (the sizing switched by an environment variable, since removed) were run alternately for six rounds of three repeats of 300 frames, so both saw the same load drift. A figure is the median of the rounds' medians with the range of the rounds in brackets, in milliseconds; a change is claimed only where the ranges do not overlap.

| 4,000 bodies | Unsized | Sized | |
| --- | --- | --- | --- |
| median | 6.683 [6.195..7.122] | 6.691 [6.360..7.390] | overlap |
| p95 | 7.903 [7.226..8.324] | 7.880 [7.584..8.803] | overlap |
| p99 | 8.377 [7.389..8.920] | 8.719 [8.253..9.930] | overlap |
| max | 12.575 [8.665..27.962] | 13.361 [9.496..15.671] | overlap |
| bytes allocated a frame | 27,019 [23,944..29,805] | 0 | removed |
| largest frame allocated | 2,555,952 B | 0 | removed |

At 1,000 bodies the median was 1.166 [1.138..1.181] unsized and 1.163 [1.144..1.194] sized, and at 250 bodies 0.284 [0.278..0.289] and 0.281 [0.277..0.283]; the p99 at 1,000 bodies was 1.328 [1.206..1.540] and 1.317 [1.204..1.606]. All of these overlap. **The honest result is that the sizing did not make the step faster or its p99 lower than the noise of this machine can show: it removed the allocation and the occasional largest frame, nothing else.** In the unsized runs the worst single frame in a repeat was up to 28 ms against 15.7 ms sized, which may be the 2.5 MiB frame costing a collection's worth of time, but the sized maximum's range overlaps the unsized one and it is not claimed. Neither build collected a generation 0, 1 or 2 within these 300-frame runs (the allocation was a few lumps, not a stream); the recorded baseline before this change had seen one of each at 4,000 bodies. The unsized builds also show 24 B a frame at 250 and 1,000 bodies: that is the switch's own string read, not the engine.

**The 4,000-body p99.** The ticket names no numeric target, so none is claimed as met or missed. The p99 before and after is 8.377 ms and 8.719 ms in the table above, ranges overlapping. The stored baseline's physics2d rows were re-recorded in a busier sitting than the rounds above (medians at 250 / 1,000 / 4,000 bodies 0.280 / 1.181 / 7.858 ms, p99s 0.374 / 1.450 / 9.619 ms, the spread of the five medians 21 / 1 / 3 percent), which is why its 4,000-body median is higher than any round's here.

**Allocation is now zero.** After the warm-up every frame at every count allocates 0 B, mean and largest, in every phase, with no collection. `eng/frame-bench.json` no longer has a `physics2d` entry, so the default budget of 0 B applies to it, and a Case in the frame bench suite asserts the zero directly for the worst of 200 frames at 250, 1,000 and 4,000 bodies, after 60 frames of warm-up, so a budget entry cannot loosen it. The Physics 2D suite holds the same for a Scene step of a mixed pile of 1,500 bodies and for the engine alone (a sized world grows no pool after its first step; an unsized world does, as the control). The red check: with the Scene's call to `Reserve` disabled, the Scene Case fails with 705,752 B allocated at step 110.

**The next optimisation was not made.** The profile above is flat. The two biggest costs, the narrow phase and the solver, are the ones ticket 12 already optimised (the SIMD-wide contact solver, the manifold functions), the next, the pair queries of the broad phase at 12 percent, only exist while the pile forms, and the Scene's own four phases are 10 to 12 percent together, of which Reconcile, the largest, is 6 percent. The rounds' medians at 4,000 bodies range from 6.2 to 7.4 ms, 18 percent of the median, so a change would have to take more than about a fifth of the frame to show against this noise; removing the whole of Reconcile would take 6 percent. Candidates for a later ticket, in the order the profile puts them: skip the unchanged Components in `Reconcile` and `PushState` with a per-Entity version (Scene work, up to 0.5 ms at 4,000), a manifold cache that skips the narrow phase for a pair of resting bodies that moved less than a tolerance (changes the result, so it needs an ADR and new Recordings), and a parallel narrow phase (which needs its own determinism design). None of these was tried, because none can be shown to beat the noise from this profile, and a change that cannot be shown to beat the noise is not kept.

**Not measured.**
- Box2D: the managed port follows Box2D 3.1.1 and is bit-exact against recordings made from it, but no Box2D build is available to this repository (the oracle harness produces recordings, not timings), so the ratio of this engine's step to Box2D's on the same pile is **not measured**. Nothing here says how close the port is to the native engine.
- Quiet-machine timings: every number here was taken under load.
- Pools under churn (bodies created and destroyed every step) and under mass sleeping and waking: the scene never does either, so a pool that grows with them is not seen.
- Windows arm64, Linux, macOS and the browser, for the reasons in "Not measured" below.

## The 3D stress demo

`samples/Stress3D` (ADR 0044, showcase-demos/14) is a Game that scales a 3D scene up a ladder of twelve levels, 500 to 128,000 lit, shadowed, instanced props and alpha-masked foliage with 8 to 640 skinned, animated characters, BC7 textures and tone mapping, and shows a counter of instances, draw calls and frame time. Its bench (`dotnet run --project samples/Stress3D/Stress3D.Launcher.Windows -c Release -- --backend vulkan|d3d12 --bench --size 1920x1080`) holds each level for 240 Frames after 120 Frames of settling in a real window and reports the Frame interval, not the CPU cost of recording. It is not the scene harness above: it presents, so the swapchain and the display are in every number.

**Target, set before the demo was measured:** 16,000 instances, 192 of them characters (level 5), at 60 Hz. That is twice the 8,000 plain instances the baseline above records at about 1.6 ms of CPU. **Result: met on both Backends**, mean interval 16.67 ms with 1,421 draw calls.

**Taken under load, on one machine.** An Intel Core i9-9900KF and an NVIDIA GeForce RTX 2060 SUPER, driving a 3840 by 2160 desktop at 59 Hz, bench window 1920 by 1080, Release, CoreCLR, with other builds and test runs on the machine the whole time. The figures are that day's, on that machine.

Vulkan (mean, median, 95th percentile and worst Frame interval in ms; allocation per Frame is the median of the window):

| Level | Instances | Characters | Draw calls | Mean | Median | p95 | Max | Alloc/Frame | Budget |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| 0 | 500 | 8 | 56 | 16.70 | 6.71 | 51.13 | 52.01 | 6,936 B | held |
| 1 | 1,000 | 16 | 122 | 16.67 | 4.49 | 51.04 | 55.45 | 7,192 B | held |
| 2 | 2,000 | 32 | 227 | 16.69 | 6.42 | 51.07 | 55.38 | 7,704 B | held |
| 3 | 4,000 | 64 | 388 | 16.62 | 14.72 | 31.34 | 38.80 | 9,768 B | held |
| 4 | 8,000 | 128 | 537 | 16.69 | 16.63 | 29.98 | 34.90 | 11,816 B | held |
| 5 | 16,000 | 192 | 1,421 | 16.67 | 17.18 | 27.62 | 28.93 | 13,864 B | held (target) |
| 6 | 24,000 | 224 | 2,366 | 17.79 | 17.36 | 22.01 | 26.04 | 14,888 B | broken |
| 7 | 32,000 | 256 | 2,810 | 24.52 | 24.33 | 29.46 | 33.76 | 15,912 B | broken |
| 8 | 48,000 | 320 | 2,973 | 30.88 | 30.26 | 37.73 | 49.24 | 19,000 B | broken |
| 9 | 64,000 | 384 | 6,071 | 29.71 | 28.55 | 37.19 | 46.72 | 20,008 B | broken |
| 10 | 96,000 | 512 | 4,478 | 39.69 | 38.35 | 45.28 | 89.20 | 25,144 B | broken |
| 11 | 128,000 | 640 | 11,514 | 54.50 | 54.35 | 59.21 | 72.08 | 30,336 B | broken |

Direct3D 12:

| Level | Instances | Characters | Draw calls | Mean | Median | p95 | Max | Alloc/Frame | Budget |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| 0 | 500 | 8 | 57 | 16.67 | 16.67 | 16.76 | 17.07 | 5,328 B | held |
| 1 | 1,000 | 16 | 122 | 16.67 | 16.67 | 16.75 | 17.04 | 5,584 B | held |
| 2 | 2,000 | 32 | 227 | 16.67 | 16.67 | 16.78 | 16.99 | 6,096 B | held |
| 3 | 4,000 | 64 | 388 | 16.67 | 16.67 | 16.76 | 17.05 | 7,120 B | held |
| 4 | 8,000 | 128 | 537 | 16.67 | 16.67 | 16.77 | 16.95 | 9,168 B | held |
| 5 | 16,000 | 192 | 1,421 | 16.67 | 16.67 | 16.76 | 16.86 | 11,216 B | held (target) |
| 6 | 24,000 | 224 | 2,361 | 16.81 | 16.67 | 19.76 | 22.72 | 12,240 B | held |
| 7 | 32,000 | 256 | 3,044 | 20.38 | 19.52 | 28.47 | 31.47 | 13,264 B | broken |
| 8 | 48,000 | 320 | 2,329 | 35.38 | 35.45 | 43.44 | 50.75 | 16,352 B | broken |
| 9 | 64,000 | 384 | 6,024 | 41.05 | 40.54 | 51.86 | 61.49 | 18,400 B | broken |
| 10 | 96,000 | 512 | 5,717 | 40.73 | 38.91 | 51.48 | 56.66 | 22,496 B | broken |
| 11 | 128,000 | 640 | 10,083 | 54.11 | 53.83 | 57.93 | 66.72 | 27,680 B | broken |

**What the numbers say.** The budget first breaks at level 6 on Vulkan (24,000 instances) and at level 7 on Direct3D 12 (32,000 instances). The rule is the mean interval over the window against 16.67 ms plus 1 ms: both swapchains are FIFO and the Backends cannot turn vertical sync off, so a Frame cannot be shorter than the display's, a level that holds shows 16.67 whatever its headroom, and the figures cannot say how much headroom a held level has. The Vulkan median and 95th percentile at the light levels (4 to 7 ms median, 51 ms p95, with the mean at 16.67) are a bursty presentation on this machine's swapchain, not slow Frames, which is why the verdict is the mean and not either. Draw calls are not instances: culling splits a run of one mesh and one material into its visible parts (ADR 0037) and each skinned character is a draw, so 128,000 instances are 10,000 to 11,500 draws, and the draw count does not rise monotonically with the level because the visible part of each run depends on where the camera is.

**Allocation is zero in the Game and in the Presenter and is not zero in the Backends.** Cases hold a warm Frame of the Game's rules and of `StressPresenter` (on the Null Backend) at 0 B. On the real Backends the Frame still allocates the 5 to 30 KB above, growing with the draw count, which is the Backends' own command recording and is not fixed here. Building the demo found and fixed two per-call allocations in the engine (`AnimationClip` binding lookup and `BindingState` validation), both held by Cases, and the bench prints the allocation per Frame so the remainder is visible.

**Not measured.** The GPU's own time (no timestamp queries); any other GPU or CPU; the Linux Launcher in a window; the browser on a real GPU (the browser build was run on SwiftShader, a software rasteriser, and shows only that it draws and steps); the stress goldens on lavapipe.

## The 2D stress demo

The stress demo of showcase-demos/13 (`samples/Stress2D`, ADR 0045) puts the numbers of this document on one screen: animated sprites, Particles and a pile of physics bodies at once, climbing a ladder of ten steps and judged against a target set from the baseline.

**The target.** 50,000 sprites, 32,768 live Particles and 1,000 bodies at a median frame of 16.7 ms. It is set from this document: the 50,000-sprite frame on Vulkan is 9.8 ms in the baseline, the Particle scene 0.1 ms and the 1,000-body Physics 2D step 1.25 ms, 11.2 ms together, which leaves the demo's own Systems and its counter a third of the budget. The ladder goes from 2,000 sprites, 2,048 Particles and 100 bodies to 200,000 sprites, 65,536 Particles and 2,000 bodies; the first eight steps climb in every load and the last two in sprites alone, because the first ladder, which ended at 100,000, never broke the budget on this machine and a counter that cannot show the break is not a stress test. Each step is held 240 Fixed Updates and judged by the median of its settled frames.

**The result, measured.** Intel Core i9-9900KF (16 logical processors), NVIDIA GeForce RTX 2060 SUPER, Windows 11 (10.0.26200) x64, .NET 11, with `--report` of the Windows Launcher: no window, a headless clock stepped as fast as the machine goes, drawn into an offscreen 1280 by 720 target, 200 settled frames a step, one Fixed Update a frame. **Taken under load**: the machine is shared with other builds and test runs (eighteen `dotnet` and `node` processes were running), and the program cannot tell the load, so every figure here is an upper estimate of a quiet machine's by an amount that is not known.

| Step | Sprites | Particles | Bodies | Vulkan median [p95] ms | Direct3D 12 median [p95] ms |
| --- | --- | --- | --- | --- | --- |
| 1 | 2,000 | 2,048 | 100 | 0.95 [1.67] | 1.61 [1.74] |
| 2 | 5,000 | 4,096 | 200 | 0.83 [1.19] | 0.73 [0.96] |
| 3 | 10,000 | 8,192 | 400 | 1.24 [1.44] | 1.18 [1.33] |
| 4 | 20,000 | 16,384 | 600 | 1.69 [1.88] | 1.74 [2.08] |
| 5 | 35,000 | 24,576 | 800 | 3.12 [3.99] | 3.38 [5.52] |
| **6 (the target)** | **50,000** | **32,768** | **1,000** | **4.61 [6.09]** | **5.07 [6.28]** |
| 7 | 75,000 | 49,152 | 1,500 | 6.41 [6.98] | 7.63 [9.73] |
| 8 | 100,000 | 65,536 | 2,000 | 8.92 [10.32] | 9.70 [13.96] |
| 9 | 150,000 | 65,536 | 2,000 | 13.42 [16.49] | 15.55 [22.89] |
| 10 | 200,000 | 65,536 | 2,000 | 18.54 [30.94] | 18.58 [20.47] |

**The target was met on both Backends** (median 4.61 ms on Vulkan and 5.07 ms on Direct3D 12 at step 6, against 16.7 ms), **and the 16.7 ms budget broke at step 10, 200,000 sprites, on both** (18.54 and 18.58 ms). This is the frame as the demo's own Render System times it (`StressScreen`, into `FrameBudget`): the CPU's work and its wait on the GPU, not GPU time (there are no timestamp queries). Step 1's median is above step 2's on both Backends, which was not investigated; no claim is made about it.

**A window.** The same ladder was run on a real window on this machine, over Vulkan and over Direct3D 12 (`--until-done`), each for about a minute: 3,505 Frames drawn on Vulkan and 3,442 on Direct3D 12, the last Frame with 202,121 and 202,110 sprites. A window presents on the display's refresh (60 Hz here), so every step that fits in a frame shows a median of 16.4 to 16.7 ms and the step table says only that the budget held; the break was at step 9 on Vulkan (150,000 sprites, median 19.53 ms, 21.50 ms at p95) and at step 10 on Direct3D 12 (median 27.00 ms), with the demo's default tolerance of 10 percent over the budget. The windowed runs show that the demo runs and draws on both Backends there; they are not a measurement of speed, and `--report` is. They did not look at the picture: the pixels are held by the Cases of `tests/DotNetGE.Images.Cases`, on Vulkan and on Direct3D 12 (the latter on WARP, not on the RTX), against a golden recorded on Mesa lavapipe. The browser build ran only on headless Chromium over SwiftShader (software) in the `stress-2d` lane; its frame time on a real GPU was not measured.

**Allocation.** After warm-up the Game's Fixed Updates (its Systems and the physics step), the gathering of what to draw, the counter's text and the frame meter add no allocation to the engine's own frame, asserted by Cases in `tests/DotNetGE.Stress2D.Cases`. The Game runs on the serial executor, because the parallel executor allocates for each batch it schedules. The GPU frame's allocation is not asserted here: it is the renderers' (the frame bench holds them).

**Not measured.** A quiet machine; the browser on a GPU; Linux (the Launcher builds, nothing was run on a Linux machine); a display faster than 60 Hz; the GPU's own time.

## Noise

The harness repeats each result five times on a fresh scene and reports the spread of the five medians, `(max - min) / median`, and of the five p99s. On this baseline the median spread had a median of 34 percent, ran from 0.5 percent (particles on Vulkan at 65,536) to 444 percent (meshes on Vulkan at 500), and only 5 of the 24 results were inside the 25 percent threshold. An earlier full run the same day, with less going on, had a median spread of 17 percent with 17 of 24 inside it. So the spread follows the load of the machine more than the scenes: on a busy shared machine a change smaller than about a third cannot be told from noise, and p99 and max are dominated by whatever else was scheduled. The harness lists a result over the threshold as noisy, and a regression alert needs the change to exceed the earlier run's own spread, so a noisy baseline hides small regressions rather than raising false alarms. The 25 percent threshold is expected to tighten once the nightly runner's history shows how quiet that machine is.

## Not measured

The harness lists these in every result, and they stay open until someone runs it there:

- Windows arm64, Linux x64, Linux arm64 and macOS arm64: no run of this harness has been made on them. The Linux GPU path (lavapipe) in particular is not verified, and the driver version is read from the Windows registry only, so it is `unknown` elsewhere.
- GPU time: there are no timestamp queries, so a GPU-bound scene's frame time is the CPU's wait for the GPU.
- Presentation: the scenes draw into an offscreen target and never present, so swapchain, compositor and vertical-sync time is not in any number.
- The browser (WebGPU, Command Stream replay cost and the browser's frame pacing) and Mono WebAssembly: the browser hosts run the portable Cases only, and the harness has no WebGPU frame-time path.
- NativeAOT: the harness runs on CoreCLR because it compiles WGSL at run time; NativeAOT timings of the ECS and Physics 2D scenes are not measured.
- Box2D: the ratio of the Physics 2D step to the native Box2D 3.1.1 it is ported from, on the same pile, is not measured; no Box2D build is available to this repository (see "The Physics 2D profile and pool pre-sizing").
