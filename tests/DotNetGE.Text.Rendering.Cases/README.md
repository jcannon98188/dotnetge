# DotNetGE.Text.Rendering.Cases

The portable text rendering suite: glyph rasters, distance fields, the Glyph Atlas and Text Layout (ADR 0015, ADR 0026).

- Role: ADR 0020's oracle-first testing of the rasteriser and the atlas, run on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Text.Rendering.Cases.Host` and `.Host.Wasm`).
- Raster Cases (`text-raster-*`): the managed rasteriser against a Recorded Oracle Output of FreeType (`tests/recordings/freetype/rasters.txt`: four OFL fonts, sizes 12, 20 and 36, a fixed character set) within the named tolerances of `tolerances.json`, plus analytic models (squares on half pixels, curve areas, winding).
- MTSDF Cases (`text-mtsdf-*`): the exact signed distance in the alpha channel against a brute-force reference, the median of the colour channels against FreeType's coverage (a distance is not an area, so the tolerance is loose and a separate inside and outside disagreement metric checks the shape), and analytic corner Cases.
- Atlas Cases (`text-atlas-*`): reference-model Cases over random workloads. The glyph source is the model (it says which image every key must hold) plus brute-force overlap and bounds checks, a model of the per-Frame budget, and the rules that pages are never resized or moved and that a Memory Warning releases only pages the Frame did not use.
- Layout Cases (`text-layout-*`): known answers from the font's own metrics (line boxes, wrapping, hard breaks, alignment, spans, caret stops, hit-testing, selection rectangles) and a reference-model Case for the cached layout Service (a random sequence of requests, edits, invalidations, locale changes and sweeps, compared with an uncached layout and with a model of the least-recently-used cache).
- Tolerances: every tolerance is named in `tolerances.json` with its reason; `RenderingTolerances` loads them, and `DNGE0024` rejects a zero. The fonts are fetched into the git-ignored Oracle cache by `oracles fetch` and embedded at build time; a missing font skips its Cases on a developer machine and fails under `CI=true`.
- The FreeType recording is made by `dotnet run --project tests/DotNetGE.Text.Rendering.Cases.Host -- record-freetype` (see `eng/oracles/README.md`). The image Cases that draw this text through the RHI are in `tests/DotNetGE.Images.Cases`.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `TextRendering`); changing the suite means changing that file.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`, `DotNetGE.Text`
