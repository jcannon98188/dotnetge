# DotNetGE.Benchmarks

The nightly wall-clock benchmarks: one executable that times a fixed scene of each engine layer ADR 0027 names and writes the medians as JSON.

- Role: the measurements behind the nightly benchmark history. Scenes: `ecs-iteration` (50,000 entities, position += velocity over the chunks), `mixer` (16 looping Voices, 10 seconds of stereo on the Offline Backend), `physics2d-step` (a pile of 48 bodies, 120 steps through the ECS layer), `gui-layout` (1,000 flex items, 20 full layouts). Text layout joins when the Text package has a public layout API.
- Each scene is built untimed for every run, warmed up three times and timed fifteen times; the number is the median. `dotnet run --project tests/DotNetGE.Benchmarks --configuration Release -- --out artifacts/benchmarks/results.json` runs them (`--scene <name>` runs one).
- It is run by `build.cmd benchmarks [--history <directory>]` (the `benchmarks` lane of `eng/Build`), which compares each median with the stored history and alerts on the percentage in `eng/benchmarks.json`. Wall-clock time on a hosted runner is too noisy, so the nightly workflow runs it on the one self-hosted machine and it never gates a merge.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Audio`, `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Gui`, `DotNetGE.Physics2D`
