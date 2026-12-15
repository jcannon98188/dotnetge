# DotNetGE.Text

The managed text stack: shaping, line breaking, glyph atlases.

- Layer: `src/` (runtime).
- ADRs: 0015, 0024, 0026 (see `docs/adr/`).
- Target: net11.0.
- Implemented so far: the Unicode algorithms in `Unicode/` (grapheme, word and line segmentation and the bidirectional algorithm; see `Unicode/README.md`), and (engine-v1-build/30) a managed OpenType font parser in `Fonts/` (sfnt, cmap, hmtx, GDEF, GSUB, GPOS, TrueType and CFF) and a Latin-script shaper in `Shaping/` that follows HarfBuzz 15.2.0's default shaper (normalisation, GSUB, GPOS, mark and default-ignorable handling, user features). The shaping types are internal.
- The Unicode data is generated at build time by `DotNetGE.Text.Generators` from the pinned UCD files in `Unicode/ucd`, referenced as an analyzer.
- The shaper's normaliser also needs canonical decompositions, combining classes and general categories, which the shared data does not carry yet. `Unicode/UnicodeTables.g.cs` holds them for Unicode 18.0.0, the version HarfBuzz 15.2.0 ships (regenerate with `node src/Text/Unicode/generate-unicode-tables.mjs <repo root>` after `oracles fetch`). Folding them into the shared generator, and moving the pin to one Unicode version, is a follow-up.
- Tests: `tests/DotNetGE.Text.Unicode.Cases` and `tests/DotNetGE.Text.Shaping.Cases` (run on CoreCLR, NativeAOT and Mono WASM). The shaping Cases compare the shaper with Recorded Oracle Outputs of hb-shape over hash-pinned OFL fonts, with a committed allow-list.
- Not implemented in the shaper: complex scripts, the `kern` table, AAT, fallback mark positioning for fonts without GPOS, and device tables. Line breaking integration and glyph atlases arrive with their engine-v1-build tickets.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Text.Generators`
