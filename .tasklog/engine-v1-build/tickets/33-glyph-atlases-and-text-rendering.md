---
kind: ticket
title: Glyph Atlases and text rendering
status: resolved
blocked_by: [7, 20, 30, 32]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T06:51:08Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0018, 0020, 0033). Large ticket; split by rasteriser / atlas / layout Service if it overflows a context window.

**What to build:** On-demand bitmap and MTSDF Glyph Atlases, the cached text layout Service and text rendering. Atlas page release is the only action taken under a `MemoryWarning`.

**Acceptance criteria**
- [ ] Glyph rasters stay within ratcheting tolerances of FreeType rasters.
- [ ] Text image tests match goldens on software adapters.
- [ ] The layout Service cache is covered by reference-model tests.

## Answer

Merged to integration/engine-v1-build as 6dec38c; `.\build.cmd ci` exit 0 (real exit code captured). Glyph Atlases and text rendering: managed rasteriser compared with recorded FreeType output (four OFL fonts, three sizes) within named ratcheting tolerances; text image tests match goldens at channel tolerance 2 (goldens recorded on lavapipe from WSL, bitmap and MTSDF also matched on the local RTX 2060 SUPER within 1 level); Layout Service cache covered by a reference-model Case against uncached layout and an LRU model; MemoryWarning releases atlas pages only, with a Case checking the redraw is byte-identical. 36 Text.Rendering Cases on CoreCLR, NativeAOT and Mono WASM. Unverified: the sampler/`textureSample` path on Vulkan (text shader uses `textureLoad`); CI lavapipe Mesa version vs the golden's; Tint Cases skipped locally (ran in CI only); CFF has a 24-level outlier, composite offsets, `seac` accents and fractional sizes are not covered, `raster-area-relative-error` loose at 0.01; shaper is Latin-only and LTR-only (RTL only mirrors alignment; no bidi, ligature carets or colour glyphs); the FreeType recording uses `record-freetype`, so DNGE0021 does not cover it; MTSDF Case time on Mono WASM not separately checked.
