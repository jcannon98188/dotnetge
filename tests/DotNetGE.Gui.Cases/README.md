# DotNetGE.Gui.Cases

The GUI layout suite: differential Cases against recorded headless-Chromium output over a corpus seeded from Yoga's fixtures, plus hand-written Cases for the tree API, the measure hook and incremental layout, the interaction Cases (routing, Focus, consumption, Recordings) that drive a headless Game, and the Style and Theme Cases.

- Role: the proof of ADR 0012 and ADR 0020 for the layout engine: a supported property behaves as in CSS, checked against Chromium. Hosted by `DotNetGE.Gui.Cases.Host` (CoreCLR and NativeAOT) and `.Host.Wasm` (Mono WASM).
- Ships: no, repo-only.
- The recordings in `tests/recordings/gui-layout` (`*.html` inputs, `*.out.html` recorded outputs) are embedded, so the Cases need no browser and no file system. `tolerances.json` holds the one layout tolerance and `deviations.json` the justified list of roots that are allowed to differ (currently none) and the count of text roots that are skipped because text measurement belongs to the font stack.
- Regenerating the pages: `node eng/oracles/gui-layout/make-pages.mjs <yoga checkout>`, then `oracles record gui-layout-*` (see `eng/oracles/README.md`).
- CI expects exactly the Case count in `eng/case-counts.json`; changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Gui`, `DotNetGE.Platform.Headless`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
