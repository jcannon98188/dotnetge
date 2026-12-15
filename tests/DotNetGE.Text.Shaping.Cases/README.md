# DotNetGE.Text.Shaping.Cases

The portable Latin shaping suite: the managed font parser and shaper against the Recorded Oracle Outputs of HarfBuzz's `hb-shape`.

- Role: ADR 0020's oracle-first testing of the shaper (ADR 0015), run on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Text.Shaping.Cases.Host` and `.Host.Wasm`).
- One Case per recording (`hb-shape-<font>-<variant>`): seven OFL fonts (hash-pinned corpora in `eng/oracles/manifest.json`) times three feature sets (`default`, `nokern` for `-kern,-liga,-clig,-calt`, and `extra` for a wide set of optional features). The input is `tests/recordings/hb-shape/corpus-latin.txt`. Each corpus line is shaped and printed in `hb-shape --no-glyph-names` form, then compared with the recording; there is no tolerance.
- The recordings come from HarfBuzz 15.2.0 (`oracles record`). The fonts are fetched into the git-ignored Oracle cache by `oracles fetch` and embedded at build time (the `ci` lane fetches before it builds), along with the recordings, because a NativeAOT or WASM host has no repo to read. A missing font skips its Cases on a developer machine; under `CI=true` the build and the Cases fail.
- `allowlist.txt` lists the justified differences from HarfBuzz, one `<recording> <line>: <reason>` per entry. A listed line must still differ, so the list cannot go stale. Adding an entry is a review decision.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `TextShaping`); changing the suite means changing that file.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Text`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
