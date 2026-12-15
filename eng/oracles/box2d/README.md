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
