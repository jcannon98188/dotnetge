---
kind: ticket
title: Text assets and localisation
status: resolved
blocked_by: [11, 33]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T11:21:47Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0018, 0026).

**What to build:** Font families and stacks, coverage-based font subsetting at bake, String Tables with a typed key catalogue, CLDR data, run-time locale change, text spans and message markup.

**Acceptance criteria**
- [ ] A missing String Table key is a compile error through the typed catalogue.
- [ ] Locale changes at run time re-resolve text without restart.
- [ ] Plural and format results match CLDR test data.

## Answer

Implemented on integration/engine-v1-build, merged as 9125026 (clean). Full `.\build.cmd ci` on the merged tip exited 0. Text assets and localisation: a typed `Strings` catalogue (a missing key is a compile error, covered by generator golden and compile-error Cases), `LocaleService` with localised layout re-resolving text at a Frame boundary without restart, and CLDR plural and format results checked against CLDR test data. TextLocalisation has 50 Cases. The change fragment is under `changes/`, and `eng/dependencies.json` carries the Text.Localisation entries.

Not done / carry-over:
- Glyph atlas pre-bake (the `.import` `prebake` key is refused).
- Layout fallback through Font Stacks and Families.
- WOFF and WOFF2 decoding; CFF subsetting (CFF fonts bake whole). Subsetting keeps glyph ids, so dropped glyphs get empty outlines rather than being renumbered.
- An automatic sidecar and String Table reader in the build.
- Browser and Desktop `PreferredLocales` and `LocaleChanged` wiring, scene text object forms, and a localised-reference field on `TextValue`.
- Spans and MF2: underline, strikethrough and inline images are not drawn, span language is ignored, MF2 date and time functions are unsupported. Scientific and compact number formats are allow-listed. CLDR data is not trimmed per game Locale.
- TextLocalisation was not confirmed on the CoreCLR, NativeAOT and WASM lanes (TextRendering was). Browser lane skipped on this machine (no wasm-tools workload).
