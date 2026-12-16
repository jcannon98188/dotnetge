---
kind: ticket
title: Physics3D
status: resolved
blocked_by: [3, 8]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T09:15:37Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0019, 0020).

**What to build:** The managed 3D physics package with scalar-identical SIMD and the character controller.

**Acceptance criteria**
- [ ] Results stay within named tolerances of Jolt (recorded outputs, drift-checked).
- [ ] SIMD paths are identical to scalar, including on arm64.
- [ ] The character controller passes scripted movement scenarios.

## Answer

Merged to integration/engine-v1-build as 902c4fc (conflict-free; tree identical to the implementer's verified head apart from `.tasklog/` edits); `.\build.cmd ci` exit 0. Physics3D: 91 of 91 Cases on CoreCLR, NativeAOT and Mono WASM. Acceptance criteria: results within tolerance of recorded Jolt outputs (tolerances loose with recorded reasons where contact order or manifolds differ); SIMD identical to scalar on x64 (scalar-vs-SIMD Cases pass); character controller passes scripted movement (12 Cases). Unverified or not done: arm64 SIMD parity not checked; the Jolt drift check is not wired into the oracle manifest, so the recordings are unpinned and drift only shows when regenerated; the ECS layer was written before its Cases (not strictly red-first); tilt-box topple deviates from Jolt by up to 5 cm and sphere scenes show about 9e-3 rotation drift; joint springs, position-mode motors and twist limits are not implemented; continuous collision covers only static and kinematic bodies; steady-state allocation bound is 512 bytes per step, not zero; the restore tolerance is 0.01 (measured 6.9e-3); mesh edge cases beyond the seam Case are untested in the character mover.
