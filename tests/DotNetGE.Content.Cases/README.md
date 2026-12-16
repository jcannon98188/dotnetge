# DotNetGE.Content.Cases

The Content Pack suite: Asset Ids and typed references, the bake into Content Packs, the Content Area and the budgeted asynchronous Asset Service, tested through public API only.

- Role: ADR 0017's content seam. Content is baked in memory by `ContentBaker`, served by the headless `MemoryContentArea` and loaded by an `AssetService` that a test pumps by hand or a `Game` pumps once per Frame on the virtual clock. Runs on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Content.Cases.Host` and `.Host.Wasm`).
- Covers: Asset Id vectors and path rules, byte-identical re-baking, bake-then-load round trips, Asset Sets against a naive reference model under random load and unload sequences, the per-Frame budget, named failure reasons, and that a `MemoryWarning` evicts nothing. Also BC texture baking (engine-v1-build/23): byte-identical BC4, BC5, BC6H and BC7 output, decode within named PSNR tolerances through a reference decoder (`BcDecoder`) written from the D3D11 specification, the PNG reader, the mip chain, the baked texture format, and the one-format-per-profile rule with the `DNGEBK011` and `DNGEBK012` diagnostics.
- Also covers independent reload of Assets (engine-v1-build/52, `AssetReloadCases`): a reloaded Asset stays Ready behind the same reference and takes the new data, a reload that cannot decode, read or find its Asset keeps the previous instance and says why, a batch becomes visible at one pump however the budget spreads the work, an Asset still loading or loaded during a reload ends with the new content, a second reload asked for at any moment of the first wins, a changed Asset Set takes its new members, a Game shows a reload only at the pump of a Frame, and a randomized Oracle (random edits, loads and unloads against a service mounted fresh on the final content). It reaches `AssetService.Reload`, which is internal, through `InternalsVisibleTo`.
- Also covers reading only the head of an Asset (engine-v1-build/46, `AssetReadLimitCases`): a loader that sets `ReadLimit` is given at most that many bytes plus the Content Pack range of the whole entry (`AssetContentRange`), and a loader that does not still gets the whole entry.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Content`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.Platform.Headless`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
