# DotNetGE.Recordings.Cases

The portable Recording suite: the Recording format and its replay on the headless layer, tested through the public API only.

- Role: ADR 0020's Recordings. A Tally Game (`TallyGame`: counts input, Frames, Fixed Updates, Storage completions and resumes in one Component, and answers with Platform Commands) runs a scripted session (`Scenario`) on the headless layer's virtual clock; `Capture` makes a Recording of it from outside, through the Platform seam, so the Cases do not need the recorder (a Release build has none). Runs on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Recordings.Cases.Host` and `.Host.Wasm`).
- Covers: a recorded session replaying with matching World-hash checkpoints, a Snapshot start, a damaged checkpoint and a different command being reported at their Frame, a Game that behaves differently failing, the format (unknown record types skipped, newer versions refused, damaged bytes refused, deterministic bytes) and the committed corpus.
- The corpus: `tests/recordings/game/*.dnrec` is embedded into this assembly and every Recording in it is replayed, including the legacy one whose Frame records are version 1. The corpus is made by `DotNetGE.Recordings.Tests` (see its README for how to regenerate it).
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Recordings`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Platform.Headless`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
