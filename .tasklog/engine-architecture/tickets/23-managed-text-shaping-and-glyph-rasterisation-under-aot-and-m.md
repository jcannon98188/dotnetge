---
kind: ticket
title: Managed text shaping and glyph rasterisation under AOT and Mono WASM
status: resolved
type: research
created: 2026-12-11
updated: 2026-12-11T06:17:06Z
---

## Question

What are the options for text in a managed-first, NativeAOT- and trim-safe, Mono-WASM-compatible engine? Establish from primary sources (library docs and source, licences, the Unicode and OpenType specs, NativeAOT and Mono-WASM compatibility notes):

- **Font parsing and glyph rasterisation**: managed options (StbTrueTypeSharp, SixLabors.Fonts, own TrueType/OpenType and glyph-outline code) versus native FreeType, with each one's licence, reflection use, AOT and Mono-WASM status, and maintenance health. Also the glyph-atlas techniques in use today (CPU-rasterised bitmap atlas, SDF, MSDF) and what each costs in quality, runtime work and offline tooling.
- **Shaping**: whether complex-script shaping (OpenType GSUB/GPOS) can be done in managed code (existing ports, own implementation scope) or needs native HarfBuzz, and what a Latin-plus-kerning-and-ligatures subset would cost versus full shaping.
- **Bidirectional text, line breaking and segmentation**: managed implementations of the Unicode Bidirectional Algorithm (UAX #9), line breaking (UAX #14) and grapheme segmentation (UAX #29), with licence and AOT status.
- **Colour glyphs and emoji**: COLR/CPAL, sbix, CBDT and SVG-in-OpenType support in the candidates above.
- **Localisation data**: what in .NET 11 is usable on NativeAOT and Mono WASM for culture-aware formatting, plurals and collation (ICU versus invariant mode, size cost in the browser), and what managed pluralisation or message-format libraries exist.

Facts only. The technique decision belongs to the follow-up grilling ticket on text and fonts.

## Answer

Research as of 2026-12-11. Detail, sources and an unverified list: branch `research/managed-text-and-fonts`, file `docs/research/23-managed-text-and-fonts.md`.

Font parsing, rasterisation, atlases
- StbTrueTypeSharp 1.26.13 (Unlicense OR MIT): C# port of stb_truetype using unsafe code; csproj sets `IsAotCompatible`. Its README names StbTrueTypeNext as the "safe and recommended" alternative.
- StbTrueTypeNext 1.0.3 (2026-11-12, Unlicense OR MIT): pure managed. Parses TTF and CFF, rasterises, generates SDF, kerns from `kern` and GPOS pairs, returns raw SVG glyph bytes. No GSUB, no colour rendering. csproj sets `IsAotCompatible`.
- SixLabors.Fonts 3.2.1 (2026-11-24): managed. GSUB and GPOS, bidi, UAX #14 and #29, COLR v0/v1 and SVG. Outputs outlines; rasterisation is a separate package. Licence is the Six Labors Split License 1.0: Apache-2.0 only under listed conditions, otherwise a paid commercial licence (the licence summary read puts the for-profit threshold at 1M USD gross annual revenue), plus a build-time licence validation task. csproj sets `IsTrimmable`; no `IsAotCompatible` flag found and no published NativeAOT or Mono-WASM result. `System.Reflection` appears only in its tests.
- SharpAstro.Fonts (MIT, pushed 2026-12-03, 4 GitHub stars): "pure C# equivalent of FreeType2". Per its README: hinting, CFF, COLR v0/v1, bitmap emoji, WOFF/WOFF2, and a WebAssembly demo. GPOS is pair kerning only; no GSUB found.
- Typography (LayoutFarm): GSUB/GPOS layout, no rendering. Last push 2023-09-18; GitHub reports its licence as NOASSERTION.
- FreeType 2.14.2 (2026-03-01): native, dual-licensed FTL or GPLv2. FreeTypeSharp 3.1.0 (2026-02-06, MIT) is only a binding; no WebAssembly binary found for it.
- Native code on Mono WASM goes through Emscripten `NativeFileReference` or static `.a` files, and the Emscripten version must match the runtime's.
- Atlas techniques:
  - CPU coverage atlas: not scalable, one entry per size.
  - SDF (Valve, 2007): scalable, but corners are rounded.
  - MSDF and MTSDF (Chlumsky): sharp corners; generated offline by C++ msdfgen and msdf-atlas-gen (MIT) or at runtime by managed ports (SharpMSDF, Remora.MSDFGen).
  - Slug: patent dedicated to the public domain on 2026-03-17 and reference shaders are on GitHub; the commercial library stays proprietary.

Shaping
- HarfBuzz 15.2.0 (2026-11-19, Old MIT) is native. HarfBuzzSharp 15.0.0.100 (2026-12-02, MIT) has a WebAssembly native-assets package; its Emscripten version was not checked against .NET 11.
- Managed GSUB/GPOS exists in SixLabors.Fonts (with Arabic, Indic, USE and Hangul engines) and in Typography (unmaintained since 2023). StbTrueTypeNext and SharpAstro.Fonts do kerning only.
- OpenType scope: GSUB has 8 lookup types (ligature is type 4); GPOS has 9 (pair kerning is type 2, with `kern` as a legacy fallback). Complex scripts add per-script shaping engines on top. No primary-source effort estimates were found for either scope.

Bidi, line breaking, graphemes
- Graphemes: BCL `StringInfo` has been UAX #29 compliant since .NET 5. The BCL has no bidi or line breaking.
- SixLabors.Fonts implements UAX #9, #14 and #29 (Split licence).
- Avalonia carries a port of those files with an Apache-2.0 header.
- Unicode.Bidi (MIT) does bidi only. ICU4N is old and alpha.
- None of these has a published AOT or WASM result.

Colour glyphs and emoji
- COLR needs CPAL; v1 adds a paint graph.
- SixLabors.Fonts: COLR v0/v1 and SVG; no sbix or CBDT found.
- SharpAstro.Fonts: COLR v0/v1 and bitmap emoji; no sbix found.
- StbTrueTypeNext: raw SVG bytes only.
- FreeType: COLR v0 (since 2.10) and v1 (since 2.13), SVG through client hooks.
- HarfBuzz exposes colour table data.
- Noto Color Emoji ships as CBDT/CBLC per its README.

Localisation data
- Invariant mode makes culture data invariant and string operations ordinal.
- WASM ICU data is about 24 MB full, about 1.4 MB reduced and about 0.3 MB Brotli-compressed. Relevant MSBuild properties: `InvariantGlobalization`, `WasmIcuDataFileName`, `WasmIncludeFullIcuData`, `BlazorIcuDataFileName`.
- NativeAOT follows the runtime's system ICU loading unless invariant.
- Managed plural and message libraries: MessageFormat.NET (CLDR plurals) and SmartFormat (reflection-based default sources). Fluent.Net is also listed, licence unverified.

Unverified (full list of 19 items in the file)
- Valve paper content (PDF would not open).
- Hybrid globalization on the browser.
- Invariant-mode casing in later releases.
- NativeAOT ICU behaviour (not run).
- Unicode version shipped in .NET 11.
- UAX and CLDR pages (not fetched in full).
- SixLabors.Fonts NativeAOT and Mono-WASM status.
- Licence files for FontStashSharp, MessageFormat.NET and SmartFormat (not re-read).
