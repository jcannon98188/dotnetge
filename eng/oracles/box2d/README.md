# Box2D step oracle (Physics2D)

`dump_step.c` is the harness behind the `tests/recordings/box2d/step-*.txt` Recorded Oracle Outputs that the `box2d-step-*` Cases in `tests/DotNetGE.Physics2D.Cases` compare `PhysicsWorld2D` against.

Oracle: Box2D **v3.1.1**, tag `v3.1.1`, commit `8c661469c9507d3ad6fbd2fea3f1aa71669c2fe3`, float build.

## Provenance

The recordings come from a one-off local build of that tag. They are **not** wired into `eng/oracles/manifest.json` or `eng/oracles/recordings.json`: no hash-pinned prebuilt Box2D binary exists for this oracle, so there is nothing for the manifest to pin. The recordings themselves are the pinned artefact; they are plain text and reviewable. To regenerate them, build the tag as below and run the harness. Regenerating with the same compiler produces identical bytes.

## Build and run

Needs a checkout of Box2D at the tag above, CMake, and a Visual Studio with the C++ tools (`VCVARS` can name `vcvars64.bat`; otherwise `vswhere` finds one).

```
eng\oracles\box2d\build-dump-step.bat <box2d-source-dir> <build-dir> [sse2|avx2|scalar]
<build-dir>\dump_step.exe tests\recordings\box2d            (all scenes)
<build-dir>\dump_step.exe tests\recordings\box2d falling-box stack   (some scenes)
```

`sse2` (the default) is Box2D's own default build (`BOX2D_AVX2` is OFF by default in v3.1.1). `avx2` passes `-DBOX2D_AVX2=ON` (8-wide contact solver, `/arch:AVX2`). `scalar` passes `-DBOX2D_DISABLE_SIMD=ON`.

## What the recordings contain

Each file holds the full scene description (settings, every body, shape and joint with all parameters, chains as their links, plus the pile's already-drawn random numbers), followed by Box2D's outputs: awake flags after every step, body states at the sampled steps, touching manifolds at the sampled steps, and every contact and sensor event. The Case parses that one file; it needs no random-number parity with this program. The file format is documented at the top of `dump_step.c`.

Scenes: falling-box, ball-bounce, stack, pyramid, rolling, mixed-shapes, chain-ground, kinematic, damping-gravity, filtering, sleeping, bullet, sensor-events, joint-revolute, joint-prismatic, joint-distance, joint-weld, joint-mouse, joint-motor, pile.

## Lane width and FMA

The three builds were run on every scene and their outputs compared byte for byte: SSE2 (4-wide), AVX2 (8-wide) and scalar all produce **identical** recordings (20 of 20 scenes). Lane width therefore does not change any result, which is what the scalar-versus-SIMD Cases of the engine assume of its own paths. `dumpbin /disasm` of the three executables contains no `vfmadd`, `vfmsub` or `vfnmadd` instruction: MSVC `/arch:AVX2` (default `/fp:precise`) did not contract a*b+c into fused multiply-add anywhere in Box2D or the harness, so no rounding difference arises from FMA either. The recordings were taken from the SSE2 build.

## Mapping of the engine contract onto Box2D

- `PhysicsSettings2D.JointHertz` and `JointDampingRatio` are applied to every joint with `b2Joint_SetConstraintTuning`; `ContactPushMaxVelocity` is `b2WorldDef.maxContactPushSpeed`; `ContactHertz`, `ContactDampingRatio`, `RestitutionThreshold`, `MaximumLinearSpeed`, `EnableSleep`, `EnableContinuous` are the world definition fields of the same names. Box2D 3.1.1 has no world-level hit-event threshold setting that the engine needs, so none is recorded.
- Bodies are created in index order, so `b2BodyId.index1 - 1` is the engine's body id; shapes (chain links included, in link order) and joints likewise.
- Polygon colliders are given as point clouds: the harness calls `b2ComputeHull` and `b2MakePolygon(hull, radius)`; boxes are built from their four corners as `Collider2D.Box` does. Poses are passed as the recorded cosine and sine, never recomputed from an angle.
- Shape-level event flags come from the collider flags only. Box2D 3.1.1 has no body-level event switch, so the harness derives the body's `ContactEvents` and `SensorEvents` bits from the flags of the body's shapes: a body has the bit exactly when one of its shapes has the matching flag. An engine that gates events on the body, on the shape or on both therefore reports the same events.
- Joint targetAngle and targetTranslation stay at 0; the scenes do not drive them.

# Box2D oracle harness (Physics2D collision layer)

`dump_collision.c` drives the C implementation of Box2D over a fixed corpus and writes the inputs and Box2D's outputs as plain text under `tests/recordings/box2d/`. The Cases in `tests/DotNetGE.Physics2D.Cases` replay the inputs through the managed port in `src/Physics2D` and compare, so the port is verified against Box2D's own answers (Recorded Oracle Outputs, ADR 0020).

## Provenance of the recordings

- Box2D tag **v3.1.1**, commit `8c661469c9507d3ad6fbd2fea3f1aa71669c2fe3` (https://github.com/erincatto/box2d).
- Built locally, once, as a static library with MSVC x64, Release, SSE2 (`BOX2D_AVX2=OFF`), `BOX2D_VALIDATE=OFF`, no samples, tests or benchmarks. The code never uses fused multiply-add on that target, which is what the managed port reproduces (it never calls `MathF.FusedMultiplyAdd`).
- **The recordings are NOT yet wired into `eng/oracles/manifest.json` or `recordings.json`.** Those files pin each Oracle by hash and expect a prebuilt, hash-pinned Box2D binary that can be fetched; no such binary exists yet. The recordings here came from the one-off local build above. Until a hash-pinned Box2D build is published, regenerating them needs the steps below, and a changed corpus is a reviewable diff of the text files.

## Build the Box2D static library

```
git clone https://github.com/erincatto/box2d
git -C box2d checkout v3.1.1          # commit 8c661469c9507d3ad6fbd2fea3f1aa71669c2fe3
cmake -S box2d -B box2d/build -G "NMake Makefiles" -DCMAKE_BUILD_TYPE=Release ^
      -DBOX2D_SAMPLES=OFF -DBOX2D_UNIT_TESTS=OFF -DBOX2D_BENCHMARKS=OFF -DBOX2D_DOCS=OFF ^
      -DBOX2D_VALIDATE=OFF -DBUILD_SHARED_LIBS=OFF
cmake --build box2d/build
```

Run these from an x64 Visual Studio developer prompt (`vcvars64.bat`). The library lands in `box2d/build/src/box2d.lib`. Keep the build outside this repository.

## Compile and run the harness

```
cl /nologo /O2 /Ob2 /DNDEBUG /std:c17 /MD ^
   /Ibox2d/include /Ibox2d/build/src /Ibox2d/src ^
   eng/oracles/box2d/dump_collision.c /Fe:dump_collision.exe /link box2d/build/src/box2d.lib
dump_collision.exe tests/recordings/box2d
```

`/Ibox2d/src` is needed because the harness declares `b2CollideMoverAnd*` (from the internal `src/shape.h`) and `b2AABB_RayCast` (from `src/aabb.h`) itself and links them from `box2d.lib`.

## The corpus

Every random choice comes from one 64-bit linear congruential generator (state = state * 6364136223846793005 + 1442695040888963407, the Knuth MMIX constants), seeded per recording with a fixed constant, so a rerun on the same Box2D build reproduces the files byte for byte. Floats are written with `%.9g`, which round-trips a binary32 exactly. Files are opened in binary mode, so they are LF-terminated on every platform. Lines starting with `#` are comments describing the record layout; every other line is `<tag> inputs > outputs` with space separated tokens.

| Recording | Content |
| --- | --- |
| `math.txt` | `b2Atan2`, `b2ComputeCosSin`, `b2MakeRot`, `b2UnwindAngle`, `b2RelativeAngle`, `b2IntegrateRotation`, `b2NLerp`, `b2ComputeAngularVelocity`, rotation and transform products, `b2ComputeRotationBetweenUnitVectors`, normalisation |
| `geometry.txt` | Shape tables, then per shape mass data, AABBs, point tests, ray casts (including one-sided segments), shape casts (including `canEncroach`), polygon constructors and `b2TransformPolygon`, `b2AABB_RayCast`, `b2CollideMoverAnd*` planes |
| `hull.txt` | `b2ComputeHull` on random clouds (plain, too many points, collinear, duplicates, grids, one or two points, on a circle, tiny cluster, large coordinates), `b2ValidateHull`, and polygons made from the hulls |
| `manifold-circles.txt`, `manifold-capsules.txt`, `manifold-polygons.txt` | All twelve `b2Collide*` functions over eight pose classes (random, deep overlap, parallel axis-aligned with gaps from -0.01 to 0.03, rotated parallel, large world coordinates, identical poses, 45 degree multiples, near origin) with random circles, capsules (some degenerate), segments, polygons (random hulls, boxes, rounded and offset boxes) and chain segments with ghosts. Chain capsule and polygon records also hold the `b2SimplexCache` and a second, warm-started call |
| `distance.txt` | `b2SegmentDistance` (degenerate, parallel, collinear, crossing), `b2MakeOffsetProxy` |
| `shapedist.txt` | `b2ShapeDistance` cold and warm (cache and pose carried over), with and without radii |
| `shapecast.txt` | `b2ShapeCast` pair casts and `b2GetSweepTransform` |
| `toi.txt` | `b2TimeOfImpact` over static, translating, rotating and tunnelling sweeps |
| `mover.txt` | `b2SolvePlanes` (including opposing corridors and soft limits) and `b2ClipVector` |
| `tree.txt` | `b2DynamicTree` scenes: create, move, enlarge, destroy, set category bits and rebuild operations with the returned proxy ids, tree height, area ratio and root bounds, then `Query`, `RayCast` and `ShapeCast` with several deterministic callbacks (continue, stop after k hits, clip, terminate, ignore), recording the visit order and `b2TreeStats` |

Each recording is under 600 KB.
