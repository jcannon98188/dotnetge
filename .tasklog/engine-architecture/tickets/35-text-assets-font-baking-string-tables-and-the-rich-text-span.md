---
kind: ticket
title: "Text assets: font baking, String Tables and the rich-text span format"
status: open
type: grilling
blocked_by: [28]
created: 2026-12-11
updated: 2026-12-11
---

## Question

Decide the asset-pipeline side of text (ADR 0015), on top of the asset pipeline core.

Questions to settle:
- Baking TTF, OTF and TTC fonts to engine font assets, including optional coverage subsetting, and build-time WOFF and WOFF2 decoding. The layout of the engine font asset tables themselves belongs to the text package's internals, which are specified when that package is planned.
- The optional glyph pre-bake and how it relates to the on-demand Glyph Atlases.
- String Table assets: format, key scheme, locale selection and how games declare their locales (the CLDR subset is a text package internal).
- The rich-text span format that GUI text and the World text store share.
- How these assets reload in the dev launcher.
