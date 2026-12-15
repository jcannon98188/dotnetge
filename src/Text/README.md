# DotNetGE.Text

The managed text stack: shaping, line breaking, glyph atlases.

- Layer: `src/` (runtime).
- ADRs: 0015, 0024, 0026 (see `docs/adr/`).
- Target: net11.0.
- Implemented so far: the Unicode algorithms in `Unicode/` (grapheme, word and line segmentation and the bidirectional algorithm; see `Unicode/README.md`). Shaping, glyph atlases and the rest arrive with their engine-v1-build tickets.
- The Unicode data is generated at build time by `DotNetGE.Text.Generators` from the pinned UCD files in `Unicode/ucd`, referenced as an analyzer.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Text.Generators`
