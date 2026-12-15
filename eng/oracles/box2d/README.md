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
