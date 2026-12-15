# DotNetGE.Text

The managed text stack: shaping, line breaking, glyph atlases.

- Layer: `src/` (runtime).
- ADRs: 0015, 0024 (see `docs/adr/`).
- Target: net11.0.
- Implemented so far (engine-v1-build/30): a managed OpenType font parser in `Fonts/` (sfnt, cmap, hmtx, GDEF, GSUB, GPOS, TrueType and CFF) and a Latin-script shaper in `Shaping/` that follows HarfBuzz 15.2.0's default shaper (normalisation, GSUB, GPOS, mark and default-ignorable handling, user features). The types are internal. `Unicode/` holds temporary generated Unicode 18.0.0 tables (`node src/Text/Unicode/generate-unicode-tables.mjs <repo root>`) until engine-v1-build/32 supplies the shared Unicode data.
- Tests: `tests/DotNetGE.Text.Shaping.Cases` (run on CoreCLR, NativeAOT and Mono WASM; compares the shaper with Recorded Oracle Outputs of hb-shape over hash-pinned OFL fonts, with a committed allow-list).
- Not implemented: complex scripts, line breaking, glyph atlases, the `kern` table, AAT, fallback mark positioning for fonts without GPOS, device tables, and the ZWJ followed by Extended_Pictographic cluster rule. They arrive with their own tickets.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
