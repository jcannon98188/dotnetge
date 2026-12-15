# DotNetGE.Text.Unicode.Cases

The portable Unicode suite of the text package: the Unicode conformance files (`GraphemeBreakTest`, `WordBreakTest`, `LineBreakTest`, `BidiTest`, `BidiCharacterTest`) as the exact Oracle for grapheme, word and line segmentation and the bidirectional algorithm, plus a few hand-written Cases for behaviour the files do not cover.

- Role: the exact-pass gate of ADR 0015 and ADR 0020, and the AOT and WASM proof for `DotNetGE.Text`. Hosted by `DotNetGE.Text.Unicode.Cases.Host` (CoreCLR and NativeAOT) and `.Host.Wasm` (Mono WASM).
- Ships: no, repo-only.
- The corpora are embedded from the Oracle cache (`eng/oracles/.cache`, filled by `oracles fetch`) when the project is built, because AOT and WASM hosts cannot read the cache from disk. A corpus missing from the cache skips its Cases loudly on a developer machine and fails them in CI (ADR 0020). Fetch, then rebuild: `dotnet run --project eng/Build -- oracles fetch`.
- CI expects exactly the Case count in `eng/case-counts.json`; changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`, `DotNetGE.Text`
