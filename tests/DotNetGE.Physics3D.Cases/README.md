# DotNetGE.Physics3D.Cases

The portable Physics3D suite: the managed 3D physics engine against Recorded Oracle Outputs of Jolt Physics v5.3.0, by invariants and scenarios (the Physics Scene, Contact Events, queries, joints, the character mover), across Snapshot restore, and across the scalar and SIMD paths.

- Role: the proof of ADR 0019 and ADR 0020 for Physics3D. Hosted by `DotNetGE.Physics3D.Cases.Host` (CoreCLR and NativeAOT) and `.Host.Wasm` (Mono WASM).
- Ships: no, repo-only.
- `tolerances.json` holds every named tolerance with its reason (ADR 0020): tightening needs no review, loosening needs a recorded reason (`oracles check-tolerances`).
- The Jolt recordings in `tests/recordings/jolt` are embedded, so the Cases need no native Oracle and no file system. See `eng/oracles/jolt/README.md` for how they are made and the status of the drift check.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Physics3D`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Physics3D`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
