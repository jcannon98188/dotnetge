---
kind: ticket
title: "Text and fonts: shaping, rasterisation, scripts and localisation"
status: resolved
type: grilling
blocked_by: [23]
created: 2026-12-11
updated: 2026-12-11T19:50:47Z
---

## Question

Text is a shared foundation package (decided in the In-game GUI approach ticket): the GUI layers, the 2D and 3D Renderers and debug overlays all consume it. Using the findings of the managed text research ticket, decide the technique: font format and loading, glyph rasterisation (bitmap, SDF or MSDF atlas, and whether atlases are built offline or at runtime), the shaping scope in V1 (Latin with kerning and ligatures versus full complex-script shaping), bidirectional text and line breaking, colour glyphs and emoji, font fallback, the public text-layout API shared with the GUI, and how localised strings and plural rules reach text (including the browser's size budget).

## Answer

Decided in ADR 0015; vocabulary (Font Stack, Glyph Atlas, Text Layout, String Table) in GLOSSARY.md.

- We write the whole text stack in managed code (font parser, GSUB/GPOS engine, per-script shapers, rasterisers, UAX #9, #14 and #29 with generated Unicode data). Native HarfBuzz and FreeType are CI and dev test oracles only; the Unicode conformance files are the oracle for the three algorithms.
- V1 shapes every script HarfBuzz has a dedicated shaper for (Latin, Cyrillic, Greek, CJK, Hebrew, joining scripts, Indic, USE scripts, Thai, Lao, Khmer, Myanmar, Hangul), delivered in stages inside V1, each gated on its differential corpus.
- Colour glyphs: COLR v0/v1 plus CBDT and sbix, via an RGBA bitmap atlas; no SVG-in-OpenType.
- Glyph Atlases are filled on demand at runtime in two modes: exact-pixel coverage bitmap (default for GUI) and MTSDF for scaling text; optional build-time pre-bake; per-Frame generation budget; Baseline formats only, no RHI Feature.
- Fonts: TTF, OTF and TTC in, WOFF and WOFF2 decoded at build time, baked to an engine font asset; no hinting and no variable fonts in V1; no OS fonts; ordered Font Stack with per-cluster fallback.
- Layout is a cached Service over the World text store returning immutable Text Layouts (never snapshotted); rich text is spans with no engine markup parser.
- Localisation: invariant globalization everywhere, String Table assets, source-generated CLDR subset and our own MessageFormat subset, ordinal collation only.
- Shaper and atlas-source seams are internal in V1.
- Also reworded ADRs 0008 and 0009 for the DXIL gate, and pointed ADR 0012 at ADR 0015.
