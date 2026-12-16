---
kind: feature
packages: DotNetGE.Text
---
`DotNetGE.Text` adds on-demand Glyph Atlases and text rendering support: a managed glyph rasteriser that matches FreeType's anti-aliased output within ratcheting tolerances, a multi-channel signed distance field generator for scalable text, bitmap (`r8unorm`) and MTSDF (`rgba8unorm`) atlases whose pages are only ever added and whose generation is budgeted per Frame, and a cached Text Layout Service with line breaking, alignment, caret stops with direction and affinity, hit-testing and selection rectangles. Atlas page release is the only action taken under a Memory Warning. The new types are internal in V1.
