---
kind: ticket
title: "Text assets: font baking, String Tables and the rich-text span format"
status: resolved
type: grilling
blocked_by: [28]
created: 2026-12-11
updated: 2026-12-13T17:56:29Z
---

## Question

Decide the asset-pipeline side of text (ADR 0015), on top of the asset pipeline core.

Questions to settle:
- Baking TTF, OTF and TTC fonts to engine font assets, including optional coverage subsetting, and build-time WOFF and WOFF2 decoding. The layout of the engine font asset tables themselves belongs to the text package's internals, which are specified when that package is planned.
- The optional glyph pre-bake and how it relates to the on-demand Glyph Atlases.
- String Table assets: format, key scheme, locale selection and how games declare their locales (the CLDR subset is a text package internal).
- The rich-text span format that GUI text and the World text store share.
- How these assets reload in the dev launcher.

## Comments

From the content formats decision (ADR 0023): a `TextHandle` field in a Scene is written as a literal text value or a String Table key, and spawn creates the Text Store entry, resolving the key against the current locale. This ticket owns the span format and the String Table key syntax and what a literal with spans looks like in the Scene text syntax (JSON with comments).

## Answer

Decided in ADR 0024 (with glossary terms Font Family, Locale, Span and Localised Reference, and amendments to ADRs 0015, 0016, 0017, 0018 and 0023).

- Fonts: a font file bakes to an engine font asset (TTC faces are sub-assets); a `.fontfamily` groups faces by weight and italic, a `.fontstack` orders families, no synthetic bold or italic; a stack entry may carry a `locales` filter, and the shaper always gets a language (current Locale or a span's `language`). Coverage subsetting is opt-in in the font's `.import` (ranges, scripts or `coverage-from-strings`); the optional pre-bake is a sub-asset of Glyph Atlas pages per Target Profile (MTSDF by glyph set, bitmap also by physical pixel sizes) that only speeds start-up.
- Locales: declared by an assembly attribute with a default; Platform Info reports ordered preferred locales and the Input Batch gains `LocaleChanged` (ADR 0016 amended); BCP 47 lookup then the default; runtime change is a request applied at a Frame boundary once the new tables and fonts are `Ready`, with `LocaleChanged` or `LocaleChangeFailed`.
- String Tables: one `.strings` file per table and Locale, dotted keys with a 64-bit id and a generated typed `Strings` catalog, MessageFormat-subset values, default Locale defines the key set (fallback with a build warning), no PO, XLIFF or CSV importers in V1; loading fetches the current and default Locale only.
- Text values: a literal or a localised reference resolved at layout (ADR 0018 amended), so a Locale change rewrites nothing; spans are plain data with UTF-16 offsets snapped to clusters, a closed V1 attribute set (colour, size, font stack, weight, italic, underline, strikethrough, language, inline image, link tag).
- Syntax: Scenes take a plain string, an explicit literal with spans, or `{ key, args }` (no `@key` shorthand); String Table messages carry MessageFormat 2 style markup placeholders the formatter turns into spans; C# has `Text.Literal`, `Text.Localised` and a span builder, and the BBCode helper stays C# only.
- Reload: through the ADR 0017 path; font edits drop the font's atlas entries, String Table value edits reload without a Game Module Reload, key add, remove or rename changes the catalog and does reload, Scenes are not respawned.
