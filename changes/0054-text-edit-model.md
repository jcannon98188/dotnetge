---
kind: fix
packages: DotNetGE.Text
---
`DotNetGE.Text` gains the text edit model of ADR 0026 as internal code, with no public API change yet: caret and selection movement (grapheme, word, line, document and vertical moves with a remembered x), Backspace and Delete over whole grapheme clusters, typing over a selection with the span rules (inherited attributes, link tags that never grow at their edges) and the undo history (coalescing typing and delete runs, caps by count and bytes). Its movement, selection and Backspace are compared with headless Chromium `contenteditable` over the same baked font. The GUI wiring (the Text Edit State Component, composition, clipboard and the platform contract additions) follows in a later change.
