# DotNetGE.Stress2D.Cases

The portable Case suite of the 2D stress demo (ADR 0044): its ladder and target, the frame-time meter, the on-screen counter's text, the Game on the headless layer, the scripted Recording and the demo's steady-state allocation.

- Role: the sample's tests, written first as the oracle of the Game. `Rig` builds the Game on the headless layer's virtual clock and notes every Frame; `LadderCases` (the stated target, set from the baseline, and the steps that climb past it), `FrameBudgetCases` (median, p95, the step where the budget breaks, met or not met, against times fed by hand), `ReadoutCases` (the counter's four lines), `GameCases` (the ladder fills the World and steps on, the swarm stays in view, the pile rests on the floor, the same seed gives the same World), `RecordingCases` (a scripted session replays with matching World-hash checkpoints, survives its bytes, a Game that differs is caught, and the final hash is pinned across hosts) and `AllocationCases` (a Fixed Update, the gathering of what to draw, the counter and the meter allocate zero bytes in steady state). The picture is checked in `tests/DotNetGE.Images.Cases` and the GPU frame's own allocation there too.
- Runs on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Stress2D.Cases.Host` and `.Host.Wasm`).
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Stress2D`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `Stress2D.Game`, `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Platform.Headless`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
