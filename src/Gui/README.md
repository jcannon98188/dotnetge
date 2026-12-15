# DotNetGE.Gui

The retained GUI: tree, layout, focus and the GUI Service. No GPU dependency.

- Layer: `src/` (runtime).
- ADRs: 0012, 0020, 0026 (see `docs/adr/`).
- Target: net11.0.
- Layout (`Layout/`): `LayoutTree` is a tree of integer-handle nodes carrying a `LayoutStyle`, and `Compute` runs a flexbox engine that follows CSS Flexbox Level 1 section 9 (flex-direction, wrap, grow/shrink/basis, gaps, justify/align, baseline, auto margins and the automatic minimum size), `position: relative` and `absolute`, `display: none` and `contents`, `box-sizing`, `aspect-ratio`, percentages and `direction: rtl`. A property is supported only where it behaves exactly as in CSS; the differential Cases in `tests/DotNetGE.Gui.Cases` check that against headless Chromium. Leaves hold a content measure (`ILayoutMeasure`) for text and images. Layout is incremental: a clean subtree under the same constraints is not laid out again.
- The rest (tree, focus, GUI Service) arrives with its engine-v1-build ticket. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Sampling`
