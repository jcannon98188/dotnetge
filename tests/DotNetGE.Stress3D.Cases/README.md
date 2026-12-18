# DotNetGE.Stress3D.Cases

The portable Case suite of the 3D stress demo's Game (showcase-demos ticket 14, ADR 0020, ADR 0044): the ladder of levels, the rules, the frame budget and its meter, the bench's arithmetic and the Recording, run on the headless layer's virtual clock.

- Role: the sample's tests, written first as the oracle of the Game. `Rig` and `Session` build the Game and script a session; `GameCases` (the levels and their counts, what each level builds and removes, the crowd walking, that a steady Frame allocates nothing), `BudgetCases` (60 Hz is 16.67 ms, the meter breaks when the mean of its window is over the limit, with hand-worked Frame times), `BenchCases` (the median, the 95th percentile by nearest rank, the allocation median, the first level that broke and whether the target was met, each from hand-computed expectations) and `RecordingCases` (a recorded session replays with matching World-hash checkpoints, from the committed `tests/recordings/stress-3d/stress-3d-session.dnrec`, embedded into this assembly). The picture is checked in `tests/DotNetGE.Images.Cases`.
- Runs on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Stress3D.Cases.Host` and `.Host.Wasm`). The Recording is made by `DotNetGE.Stress3D.Tests` (see its README).
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Stress3D`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Platform.Headless`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`, `Stress3D.Game`
