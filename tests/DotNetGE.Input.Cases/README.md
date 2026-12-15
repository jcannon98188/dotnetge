# DotNetGE.Input.Cases

The portable Input suite: the Input Service driven by scripted and recorded Input Batches on the headless layer, tested through the public API only.

- Role: ADR 0031's Input Service and ADR 0033's Gesture thresholds. A Game with generated Actions (`TestActions`) runs on the headless layer's virtual clock; scripted Input Batches and Recordings of them drive Actions, and a probe System notes the Action State of every Fixed Update and Variable Update. Runs on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Input.Cases.Host` and `.Host.Wasm`).
- Covers: Recordings of Input Batches driving Actions deterministically, the split of a Frame's events across Fixed Updates (no edge lost or duplicated, a tap shorter than a tick shows both edges), the three consumption rules, synthesised releases on focus loss, suspend and gamepad disconnect, Action Maps (stack, exclusive maps, neutral inactive maps), Local Player device assignment and reclaim, Bindings (composites, chords, processors), rebinding with Binding Overrides loaded and saved through the Storage Area, Gestures whose thresholds scale with `PhysicalDpi`, rumble and pointer-lock Platform Commands, injection of Actions through the path networking uses, and seeded random Input Batches under invariants.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Input`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Platform.Headless`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
