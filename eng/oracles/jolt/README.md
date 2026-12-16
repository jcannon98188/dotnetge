# Jolt oracle harness (Physics3D)

`dump_jolt.cpp` drives Jolt Physics over a fixed corpus of scenes and writes the inputs it used and Jolt's outputs as plain text under `tests/recordings/jolt/`. The Cases in `tests/DotNetGE.Physics3D.Cases` replay the same inputs through the managed engine in `src/Physics3D` and compare, so the engine is checked against Jolt's own answers (Recorded Oracle Outputs, ADR 0020). The Cases embed the recordings, so they run unchanged on CoreCLR, NativeAOT and WASM. The scene definitions live in `tests/DotNetGE.Physics3D.Cases/JoltScenes.cs`; both sides must be edited together and the recordings regenerated afterwards.

## Provenance of the recordings

- Jolt Physics tag **v5.3.0**, commit `0373ec0` (https://github.com/jrouwe/JoltPhysics).
- Built locally, once, as a static library with MSVC x64, Release, `CROSS_PLATFORM_DETERMINISTIC=ON`, and every optional instruction set off (`USE_AVX2`, `USE_AVX`, `USE_SSE4_1`, `USE_SSE4_2`, `USE_LZCNT`, `USE_TZCNT`, `USE_F16C`, `USE_FMADD` all `OFF`; see `CMakeLists.txt`), so the results do not depend on fused multiply-add or on the host's instruction set.
- **The recordings are NOT wired into `eng/oracles/manifest.json` or `eng/oracles/recordings.json`.** Those files pin each Oracle by hash and expect a prebuilt, hash-pinned binary that can be fetched; no such Jolt binary exists, which is the same position as the Box2D recordings (`eng/oracles/box2d/README.md`). The recorded text files are the pinned artefact: they are small, plain text and a changed corpus is a reviewable diff. Until a hash-pinned Jolt build is published there is no automatic drift check against a freshly built Jolt; drift is detected only by regenerating with the steps below and diffing.

## Build and run

Needs a checkout of Jolt at the tag above, CMake and a C++17 compiler (Visual Studio x64 developer prompt on Windows).

```
git clone https://github.com/jrouwe/JoltPhysics
git -C JoltPhysics checkout v5.3.0
cmake -S eng/oracles/jolt -B build/jolt -DJOLT_ROOT=<path to JoltPhysics> -DCMAKE_BUILD_TYPE=Release
cmake --build build/jolt --config Release
build/jolt/dump_jolt tests/recordings/jolt
```

Regenerating with the same compiler produces identical bytes. Floats are written with `%.9g`, which round-trips a binary32 exactly.

## What the recordings contain

| Recording | Content |
| --- | --- |
| `shapes.txt` | Mass, inertia, centre of mass, local bounds and inner radius for a box, a sphere, a capsule, a convex hull and a box of another density |
| `collide.txt` | `CollideShape` between shape pairs (deepest hit): sphere-sphere, sphere-box, sphere-box-edge, box-box-face, box-box-rotated, box-box-overlap, box-box-edge, capsule-box, capsule-capsule, capsule-sphere, hull-box, hull-hull |
| `rays.txt` | Closest ray cast hits against sphere, box, rotated box, capsule (side and cap), hull and a miss |
| `steps.txt` | Stepped scenes, the state of every named body at the sampled steps: free-fall, bounce, rest-box, slide, stack3, tumble, hinge, ball, distance, slider, fixed, kinematic, ccd, capsule-lie, hull-rest, tilt-box |

## Where the engine and Jolt differ

The named tolerances in `tests/DotNetGE.Physics3D.Cases/tolerances.json` each carry the reason. The deviations that matter:

- **EPA at exactly touching cores.** Jolt's penetration-depth routine (GJK followed by EPA) is inaccurate when the cores of two shapes only just touch: `box-box-rotated` with the boxes' cores meeting at y = 1.0 gave a depth of 0.0877 where the true depth is 0.1. The corpus avoids that degenerate input: `box-box-rotated` sits at y = 0.93 and `box-box-overlap` was added for the overlapping case. The managed engine computes the depth with its own SAT and GJK and is not affected, so on such an input the engine is right and Jolt is not.
- **Contact order.** Jolt orders contacts by a hash of the body pair and takes the points of a manifold from its own clipping code; the engine has its own order. Scenes whose result depends on the order (stacks, sliding, settling, a box toppling off an edge) therefore use looser tolerances, each with a recorded reason.
- Joint springs, position-mode motors and twist limits of Jolt are not implemented; the scenes do not use them.
