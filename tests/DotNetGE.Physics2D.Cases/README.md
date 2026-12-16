# DotNetGE.Physics2D.Cases

The portable Physics2D suite: the managed 2D physics engine against Recorded Oracle Outputs of Box2D v3, by invariants and scenarios, across Snapshot restore, and across the scalar and SIMD paths.

- Role: the proof of ADR 0019 and ADR 0020 for Physics2D. Hosted by `DotNetGE.Physics2D.Cases.Host` (CoreCLR and NativeAOT) and `.Host.Wasm` (Mono WASM).
- Ships: no, repo-only.
- `tolerances.json` holds every named tolerance with its reason (ADR 0020): tightening needs no review, loosening needs a recorded reason (`oracles check-tolerances`).
- The Box2D recordings in `tests/recordings/box2d` are embedded, so the Cases need no native Oracle and no file system. See `eng/oracles/box2d/README.md` for how they are made and the status of the drift check.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Physics2D`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Physics2D`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
