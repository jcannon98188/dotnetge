# DotNetGE.CrateDash.Cases

The portable Case suite of the sample Game (ticket 55, ADR 0020): Crate Dash's rules, physics, GUI, audio cues, networking and its Recording, run on the headless layer's virtual clock.

- Role: the sample's tests, written first as the oracle of the Game. `Rig` and `Session` build the Game and script a session; `GameplayCases` (running, jumping, crates, walls, the round clock and its end), `HudCases` (the score and clock bars, the Restart button), `AudioCases` (cue sounds through an offline audio Backend), `NetworkCases` (a Client over a loopback pair sees and drives the Server's Hero) and `RecordingCases` (a recorded session replays with matching World-hash checkpoints, from the committed `tests/recordings/crate-dash/crate-dash-session.dnrec`, embedded into this assembly; the replay also runs with the cues playing through an Offline Audio Backend that mixes one Frame of samples per Frame, and the checkpoints still match, the cues are those the session played and the mix is the same every time). The Game's picture is checked in `tests/DotNetGE.Images.Cases`.
- Runs on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.CrateDash.Cases.Host` and `.Host.Wasm`). The Recording is made by `DotNetGE.CrateDash.Tests` (see its README).
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `CrateDash`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `CrateDash.Game`, `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Platform.Headless`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
