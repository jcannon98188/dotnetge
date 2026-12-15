---
kind: feature
packages: DotNetGE.Gui
---
`DotNetGE.Gui` gains the layout engine: `LayoutTree` (integer-handle nodes, `Compute`, `GetRect`) over `LayoutStyle`, the CSS flexbox properties each behaving as in CSS, with `ILayoutMeasure` for text and image leaves. Layout is incremental: a clean subtree under unchanged constraints is not laid out again.
