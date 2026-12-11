# Research 23: managed text and fonts

Ticket: engine-architecture/23. Research date: 2026-12-11. Facts only. No recommendation is made here; the follow-up grilling ticket decides.

Method: each claim below was taken from the project's own repository, README, licence file, package metadata, specification page or documentation page. Where only a secondary source or no source could be reached, the claim is listed in the "Unverified" section at the end rather than stated as fact. Versions and dates are the ones visible on 2026-12-11.

Repo context read: GLOSSARY.md, ADR 0012 (GUI is an ECS-native retained layer), ADR 0006 (Browser V1 on Mono AOT, game in a worker), ADR 0007 (SDL3 on desktop, own browser layer, own generated bindings). Constraints that bear on the options: the engine prefers managed code with SDL3 the one accepted native exception; NativeAOT plus trimming must work on desktop; the browser target is Mono AOT in a worker with a memory budget of about 512 MB; text is a shared package whose store lives in each World and is snapshotted; GUI text input handles IME and caret.

## 1. Font parsing, rasterisation and atlas techniques

### 1.1 Candidates

| Candidate | Version / date | Licence | Managed? | Scope (from its own docs and source) |
| --- | --- | --- | --- | --- |
| StbTrueTypeSharp | 1.26.13 (10 NuGet versions; stb 1.26 port) | Unlicense OR MIT | Yes, C# port generated from stb_truetype.h; uses unsafe code and a C-runtime shim (`Hebron.Runtime`) | TrueType rasteriser. Its README says StbTrueTypeNext is "the safe and recommended alternative". The csproj sets `IsAotCompatible` and `VerifyReferenceAotCompatibility` for net8.0. |
| StbTrueTypeNext | 1.0.0 to 1.0.3 published 2026-11-07 to 2026-11-12; latest 1.0.3 | Unlicense OR MIT | Yes, "safe fork" of StbTrueTypeSharp | Parses `.ttf` (glyf/loca) and `.otf` (CFF); rasterises; SDF output; kerning from `kern` and GPOS pair adjustment; exposes the raw SVG document bytes attached to a glyph. The csproj sets `IsAotCompatible`. No GSUB. No colour glyph rendering. |
| SixLabors.Fonts | 3.2.1, 2026-11-24 (3.2.0 on 2026-10-09; 58 NuGet versions) | Six Labors Split License 1.0 (Apache-2.0 or Six Labors Commercial). See 1.2. | Yes | Font loading, GSUB and GPOS shaping, bidi, UAX #14 line breaking, UAX #29 grapheme, word and sentence segmentation, COLR v0/v1 and SVG glyph handling, hit testing, caret and selection geometry. Produces glyph outlines and metrics; rasterisation is done by a separate package (SixLabors.ImageSharp.Drawing). |
| SharpAstro.Fonts (SharpAstro/Fonts.Lib) | repository pushed 2026-12-03; NuGet versions 0.1 to 1.0.x | MIT | Yes, "pure C# equivalent of FreeType2" | README status: TrueType hinting, CFF outlines, COLR v0/v1, bitmap emoji, variable fonts, Type 1, WOFF/WOFF2, CJK variation selectors; a WebAssembly demo page is linked. 4 GitHub stars at time of reading (young project). GPOS is limited to pair kerning and no GSUB was found. |
| Typography (LayoutFarm/Typography) | repository last pushed 2023-09-18 | GitHub reports NOASSERTION (multiple licences by folder) | Yes | Font reader (TrueType, OpenType, CFF, WOFF, WOFF2) plus "glyph layout" with GSUB and GPOS; its README states "No Visual/Graphics Rendering Here". No push for over three years. |
| FontStashSharp | 1.3.10 (51 NuGet versions) | MIT (per repository; not re-read in this session beyond the README) | Yes, uses a stb_truetype port by default; FreeType is an optional backend; HarfBuzzSharp credited as an optional shaping integration | Text rendering library for MonoGame, FNA, Stride, Kni and generic C# engines: runtime TTF loading, atlas management, text effects. |
| FreeType (native C) | 2.14.2, 2026-03-01 (changelog entry); 2.14.1 introduced a GPOS kerning bug noted fixed in 2.14.2 | FreeType Licence (FTL, BSD-style with credit clause) OR GPLv2 | No | Parsing and rasterisation of TrueType, CFF, Type 1 and others; hinting; SDF render mode; colour APIs (see section 4). |
| FreeTypeSharp (ryancheung) | 3.1.0, 2026-02-06 (25 NuGet versions) | MIT | Binding only; needs native FreeType | Ships native binaries for desktop and mobile targets. No WebAssembly binary was found. |
| Own TrueType/OpenType and outline code | n/a | n/a | Yes | Specification is public: OpenType 1.9.1 pages (otff, gsub, gpos, colr) updated 2024-2025 on Microsoft Learn. See 2.3 for GSUB and GPOS scope. |

### 1.2 SixLabors.Fonts licence terms (from LICENSE, 2026-12-11)

- Six Labors Split License, Version 1.0, June 2022. Works are licensed under Apache-2.0 if one of these applies: use in software under an open source or source-available licence; consumption as a transitive package dependency; consumption as a direct package dependency by a for-profit organisation under a gross annual revenue threshold (the threshold is stated in the licence as 1M USD); or non-profit and educational use. Otherwise a Six Labors Commercial Use License is required.
- The package carries a build-time licence validation task (documented in the repository; behaviour when a project falls outside the Apache-2.0 branch was not tested here).
- THIRD-PARTY-NOTICES lists bundled third-party code.

### 1.3 Reflection, AOT and trimming facts per candidate

- StbTrueTypeSharp and StbTrueTypeNext: both csproj files set `IsAotCompatible` and `VerifyReferenceAotCompatibility` for net8.0. Neither uses dynamic loading of native code.
- SixLabors.Fonts: the csproj sets `IsTrimmable` true. Source target in the repository csproj is `net10.0` (with `net11.0` added under a preview-testing flag); the NuGet metadata for 3.2.1 lists a `net8.0` target group. A search of the source tarball for `System.Reflection` found it only under `tests/`, not under `src/`. No `IsAotCompatible` property was seen in its csproj. No published AOT or Mono-WASM test result was found.
- SharpAstro.Fonts: README links a WebAssembly build, so it has run in a browser WASM environment; the runtime flavour (Blazor Mono or other) was not stated in the pages read.
- FreeTypeSharp and FreeType: native library; NativeAOT can link a static library but the repo's NativeAOT dependency policy (ADR 0007: SDL3 is the only native exception) is a repo constraint, not a library fact.
- Mono WASM and native code: ASP.NET Core 11 documentation "Blazor WebAssembly native dependencies" states that native dependencies are linked with the Emscripten toolchain via `NativeFileReference`, that static `.a` libraries can be used, and that the Emscripten version used to build the native library must match the one the .NET WASM runtime uses.

### 1.4 Atlas techniques

Sources: msdfgen and msdf-atlas-gen READMEs (Chlumsky); FreeType documentation; Valve 2007 paper (title and abstract only, see Unverified).

| Technique | What it stores | Facts |
| --- | --- | --- |
| CPU coverage bitmap atlas (hard or soft mask) | 8-bit coverage per texel at one pixel size | Rasterised on the CPU by FreeType, stb_truetype ports or a managed rasteriser. One entry per (glyph, size, optionally subpixel offset). The msdf-atlas-gen comparison table lists hard mask and soft mask as non-scalable. |
| SDF (single channel signed distance) | Distance to the nearest outline in one channel | Introduced by Green, Valve, SIGGRAPH 2007: a distance field is built from a high-resolution source image and sampled at low resolution (the paper's example uses a 64x64 texture from a 4096x4096 source, per the search summary of the slides). The msdfgen README lists SDF as scalable but with rounded corners. StbTrueTypeNext and FreeType (`FT_RENDER_MODE_SDF` in the 2.11 and later API) can generate SDF. |
| PSDF (perpendicular distance) | Single channel, distance to edge line rather than nearest point | In the msdfgen README table: sharper corners than SDF in some cases; listed alongside SDF. |
| MSDF | Three channels, median of channels recovers shape | msdfgen README table: scalable and preserves sharp corners; effects (outline, glow) need extra work. Generated offline by `msdf-atlas-gen` (C++, MIT) or at runtime by managed ports (FenzDev/SharpMSDF, Remora/Remora.MSDFGen; their maintenance status was only skimmed). |
| MTSDF | Four channels, MSDF plus true SDF in alpha | msdfgen README: supports effects such as outlines while keeping sharp corners. |
| Direct curve rendering (Slug) | Outline curves in a texture, resolved per pixel in a shader | Eric Lengyel dedicated the Slug patent to the public domain on 2026-03-17 (author's blog post; secondary reports on 2026-03-18 and 2026-03-20). Reference shader code is on GitHub (EricLengyel/Slug) and the README says it may be used freely; the commercial Slug Library stays proprietary. Not researched further. |

Costs stated by the sources:

- Runtime cost for coverage atlas: rasterise per size on demand; memory grows with distinct sizes and glyphs.
- MSDF and SDF: one glyph entry serves many sizes; generation happens offline (msdf-atlas-gen produces atlas image and JSON metrics) or at runtime in managed code; fragment shader needs a median or distance-threshold step.
- Offline tooling: `msdfgen` and `msdf-atlas-gen` are C++ command-line tools (MIT); managed ports exist as libraries.

## 2. Shaping (GSUB and GPOS)

### 2.1 Managed options

- SixLabors.Fonts: README and source show GSUB and GPOS lookups, shaping engines for Arabic, Indic, Universal Shaping Engine, Hangul and others, kerning, ligatures. (Licence in 1.2.)
- Typography (LayoutFarm): GSUB and GPOS "glyph layout"; unmaintained since 2023-09-18.
- StbTrueTypeNext: kerning only (`kern` and GPOS pair adjustment); no GSUB.
- SharpAstro.Fonts: GPOS limited to pair kerning; no GSUB found.
- HarfBuzzSharp (managed binding of native HarfBuzz) is not managed shaping.

### 2.2 Native HarfBuzz

- HarfBuzz 15.2.0 released 2026-11-19 (15.1.0 on 2026-11-04, 15.0.0 on 2026-10-22). Licence: "Old MIT" (COPYING).
- HarfBuzz documentation ("Why do I need a shaping engine?") states that complex scripts need script-specific shaping beyond table lookups.
- HarfBuzzSharp 15.0.0.100 published 2026-12-02 (MIT, 191 NuGet versions). HarfBuzzSharp.NativeAssets.WebAssembly 15.0.0.100 published 2026-12-02 provides a WebAssembly native asset, so a prebuilt Emscripten-linked HarfBuzz exists for the Mono WASM route. Whether it matches the Emscripten version used by .NET 11 was not verified.
- SkiaSharp.HarfBuzz 4.159.0 published 2026-12-02.

### 2.3 Scope of a Latin subset versus full shaping (from the OpenType specification)

- GSUB has 8 lookup types (single, multiple, alternate, ligature, contextual, chaining contextual, extension, reverse chaining single). Ligatures are lookup type 4.
- GPOS has 9 lookup types (single, pair, cursive, mark-to-base, mark-to-ligature, mark-to-mark, context, chaining context, extension). Kerning is lookup type 2 (pair adjustment), with the legacy `kern` table as a fallback in many fonts.
- Features are selected by script, language and feature tags (`liga`, `kern`, `calt`, `locl`, and so on); a Latin subset needs the lookup types behind the features it enables, the feature/script/language selection tables and class definitions; complex scripts additionally require the per-script shaping engines (Arabic joining, Indic reordering, USE, Myanmar, Khmer, Hangul, Thai, Hebrew), which HarfBuzz documents as separate engines. SixLabors.Fonts ships engines for several of these scripts.
- Effort estimates in lines of code or time were not found in primary sources and are not given.

## 3. Bidi (UAX #9), line breaking (UAX #14), grapheme segmentation (UAX #29)

| Algorithm | Managed implementation | Licence | AOT / WASM status |
| --- | --- | --- | --- |
| UAX #29 grapheme clusters | BCL `System.Globalization.StringInfo` and `TextElementEnumerator`; UAX #29 compliant since .NET 5 (Microsoft Learn breaking-change note). dotnet/runtime v11.0.1 has the implementation (StringInfo.cs, generated Unicode property tables). | MIT (dotnet/runtime) | Part of the runtime; no ICU dependency for this algorithm (it uses runtime-embedded tables). The Unicode version is described only as "latest" in the Microsoft page; the exact version shipped in .NET 11 was not stated. |
| UAX #29, #14, #9 (and word and sentence breaks) | SixLabors.Fonts `Unicode` namespace (BidiAlgorithm, LineBreakEnumerator, graphemes, WordBreakEnumerator, SentenceBreak...) | Six Labors Split (see 1.2) | Trimmable per csproj; no published AOT result. |
| Same set | Avalonia `src/Avalonia.Base/Media/TextFormatting/Unicode` | Files carry the header "Licensed under the Apache License, Version 2.0 ... Ported from SixLabors/Fonts". Avalonia repository itself is MIT. | Avalonia ships to NativeAOT and WASM, but per-file status was not tested. |
| UAX #9 only | erikbra/unicode-bidi-net (Unicode.Bidi) | MIT | AOT and WASM status not documented. |
| ICU port | NightOwl888/ICU4N | Apache-2.0 / Unicode licence mix | Last versions are alpha; large data and heavier API (not checked in detail). |
| UAX #14 line breaking | BCL: none found. | | |
| UAX #9 bidi | BCL: none found. | | |

Unicode releases: UAX #29 page lists Unicode 17.0.0 (2025-08-17); a Unicode 18.0.0 draft also appears.

## 4. Colour glyphs and emoji

Specification facts (Microsoft Learn OpenType 1.9.1, COLR page last updated 2024-05-31): COLR version 0 is a stack of layers each with a CPAL palette entry; COLR version 1 adds paint tables forming a directed acyclic graph with gradients, transforms and compositing; COLR needs CPAL (COLR without CPAL is ignored). Other colour formats: `sbix` (Apple bitmap strikes, PNG), `CBDT` and `CBLC` (Google colour bitmaps), `SVG ` (SVG documents per glyph).

| Candidate | COLR/CPAL v0 | COLR v1 | sbix | CBDT/CBLC | SVG |
| --- | --- | --- | --- | --- | --- |
| SixLabors.Fonts | Yes | Yes | Not found | Not found | Yes (ColorFontSupport.cs) |
| StbTrueTypeNext | No | No | No | No | Returns raw SVG bytes only (no rendering) |
| SharpAstro.Fonts | Yes | Yes | Not found | "bitmap emoji" (CBDT per README wording) | Yes (README; rendering support to be checked) |
| FreeType 2.14.2 | v0 via `FT_Get_Color_Glyph_Layer` (since 2.10); limited built-in v0 render with `FT_LOAD_COLOR`, marked experimental | `FT_Get_Color_Glyph_Paint` etc. (since 2.13), client renders the paint graph | Yes (via `FT_LOAD_COLOR`) | Yes | Hook-based (`FT_Set_SVG_Hooks`, needs a client SVG renderer; ft2-svg_fonts) |
| HarfBuzz 15.2.0 | `hb-ot-color` API exposes palette and layer data | Paint API exposed | Yes, blob access | Yes, blob access | Yes, blob access |

Emoji sequences (flags, ZWJ, skin tones, keycaps) are specified in UTS #51; segmentation of them as one cluster relies on UAX #29 (the BCL grapheme enumerator and SixLabors.Fonts both implement UAX #29; UTS #51 conformance details were not verified).

Noto Color Emoji (googlefonts/noto-emoji): the repository README states the font is distributed in CBDT/CBLC form (and COLRv1 builds exist per the repository; details not verified). Font licence OFL 1.1.

## 5. Localisation data in .NET 11 on NativeAOT and Mono WASM

- .NET globalization modes (Microsoft Learn "globalization-icu", runtime-config "globalization"): ICU, NLS (Windows) or invariant mode. `InvariantGlobalization` true makes culture data invariant and culture-sensitive string operations ordinal; any culture other than invariant behaves as invariant. dotnet/runtime v11.0.1 docs/design/features/globalization-invariant-mode.md describes the behaviour; casing in invariant mode is documented as ASCII-only in that file, but later releases reportedly widened it (conflict, see Unverified).
- NativeAOT: Microsoft Learn NativeAOT page covers trimming and no dynamic loading; ICU loading follows the runtime's dynamic-library rules (system ICU on Linux and macOS; Windows ships ICU in the OS). App-local ICU is documented in "globalization-icu". Whether NativeAOT binaries behave exactly as the CoreCLR ICU-loading doc describes was not tested.
- Mono WASM (dotnet/runtime docs/design/features/globalization-icu-wasm.md and WasmApp.Common.targets): the runtime ships ICU as a data file. Full data is about 24 MB; reduced subsets are about 1.4 MB, about 0.3 MB when Brotli-compressed (document figures). MSBuild properties: `InvariantGlobalization`, `WasmIcuDataFileName`, `WasmIncludeFullIcuData`, `BlazorIcuDataFileName`, `InvariantTimezone`.
- Hybrid globalization (globalization-hybrid-mode.md, plus the older hybrid-globalization.md at commit 9afb7d4): delegates culture operations to the platform (Apple documented); browser status not confirmed here (see Unverified).
- ASP.NET Core 11 "Blazor globalization and localization" page documents the Blazor-side selection of data subsets and invariant mode on the browser target.

### Managed pluralisation and message formats

| Library | Version/date | Licence | Notes |
| --- | --- | --- | --- |
| jeffijoe/MessageFormat.NET | read from repo and NuGet | MIT | ICU MessageFormat syntax; CLDR plural rules built in; no reflection in the core formatter in the source read; trimmable. |
| axuno/SmartFormat | read from repo and NuGet | MIT | Template formatting with plural, conditional and list formatters; default source extensions use reflection. |
| Fluent.Net (blushingpenguin) | read from NuGet | unverified | Port of Project Fluent; maintenance appeared low. |
| CLDR plural rules | Unicode TR35 | Unicode licence | Rules per language as data; not fetched from the CLDR site in this session (see Unverified). |

## Sources

Fonts and rasterisers
- https://github.com/StbSharp/StbTrueTypeSharp and https://www.nuget.org/packages/StbTrueTypeSharp
- https://github.com/StbSharp/StbTrueTypeNext and https://www.nuget.org/packages/StbTrueTypeNext
- https://github.com/SixLabors/Fonts (LICENSE, THIRD-PARTY-NOTICES, src/SixLabors.Fonts/SixLabors.Fonts.csproj, src/SixLabors.Fonts/Unicode/README.md, ColorFontSupport.cs) and https://www.nuget.org/packages/SixLabors.Fonts/3.2.1
- https://github.com/SharpAstro/Fonts.Lib
- https://github.com/LayoutFarm/Typography
- https://github.com/FontStashSharp/FontStashSharp
- https://github.com/freetype/freetype (docs/CHANGES, LICENSE.TXT), https://freetype.org/freetype2/docs/reference/ft2-glyph_retrieval.html, https://freetype.org/freetype2/docs/reference/ft2-layer_management.html, https://freetype.org/freetype2/docs/reference/ft2-svg_fonts.html
- https://github.com/ryancheung/FreeTypeSharp
- https://github.com/harfbuzz/harfbuzz (releases, COPYING), https://harfbuzz.github.io/why-do-i-need-a-shaping-engine.html, https://harfbuzz.github.io/harfbuzz-hb-ot-color.html
- https://github.com/mono/SkiaSharp (binding/HarfBuzzSharp), https://www.nuget.org/packages/HarfBuzzSharp, https://www.nuget.org/packages/HarfBuzzSharp.NativeAssets.WebAssembly

Specifications
- https://learn.microsoft.com/en-us/typography/opentype/spec/gsub
- https://learn.microsoft.com/en-us/typography/opentype/spec/gpos
- https://learn.microsoft.com/en-us/typography/opentype/spec/colr
- https://learn.microsoft.com/en-us/typography/opentype/spec/otff
- https://www.unicode.org/reports/tr9/, https://www.unicode.org/reports/tr14/, https://www.unicode.org/reports/tr29/, https://www.unicode.org/reports/tr51/ (named; only the UAX #29 listing of Unicode 17.0.0 was seen)

Atlas techniques
- https://github.com/Chlumsky/msdfgen and https://github.com/Chlumsky/msdf-atlas-gen
- https://github.com/FenzDev/SharpMSDF, https://github.com/Remora/Remora.MSDFGen
- https://steamcdn-a.akamaihd.net/apps/valve/2007/SIGGRAPH2007_AlphaTestedMagnification.pdf (PDF could not be read here; see Unverified)
- https://github.com/EricLengyel/Slug (README) and https://hackaday.com/2026/03/20/slug-algorithm-for-on-gpu-rendering-of-fonts-with-bezier-curves-now-in-public-domain (secondary)

Segmentation and bidi
- https://github.com/erikbra/unicode-bidi-net
- https://github.com/AvaloniaUI/Avalonia (src/Avalonia.Base/Media/TextFormatting/Unicode)
- https://github.com/NightOwl888/ICU4N
- https://learn.microsoft.com/en-us/dotnet/core/compatibility/globalization/5.0/uax29-compliant-grapheme-enumeration
- https://github.com/dotnet/runtime tag v11.0.1 (StringInfo.cs, GenUnicodeProp docs, System.Globalization.Tests.csproj)

Colour fonts
- https://github.com/googlefonts/noto-emoji

Localisation
- https://learn.microsoft.com/en-us/aspnet/core/blazor/webassembly-native-dependencies?view=aspnetcore-11.0
- https://learn.microsoft.com/en-us/aspnet/core/blazor/globalization-localization?view=aspnetcore-11.0
- https://learn.microsoft.com/en-us/dotnet/core/extensions/globalization-icu
- https://learn.microsoft.com/en-us/dotnet/core/runtime-config/globalization
- https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/
- dotnet/runtime v11.0.1: docs/design/features/globalization-invariant-mode.md, globalization-hybrid-mode.md, globalization-icu-wasm.md; src/mono/wasm/build/WasmApp.Common.targets; older docs/design/features/hybrid-globalization.md at commit 9afb7d4
- https://github.com/jeffijoe/messageformat.net, https://github.com/axuno/SmartFormat, https://github.com/blushingpenguin/Fluent.Net

## Unverified

Items below were not confirmed from a primary source in this research pass.

1. Valve 2007 SDF paper: the PDF returned binary and could not be read in this environment. The paper's title, the existence of the technique and the 64x64 from 4096x4096 example come from a search-engine summary of the slides, not a direct read.
2. SixLabors.Fonts: behaviour of the build-time licence validation task outside the Apache-2.0 branch; whether the library passes the NativeAOT analyzers; any published Mono WASM result. The 1M USD threshold figure is from the licence summary as read; re-read the LICENSE before a decision.
3. SixLabors.Fonts has no `sbix` or `CBDT` support: stated from absence in the source search, not from a feature list.
4. SharpAstro.Fonts: GSUB absence, GPOS limited to pair kerning, `sbix` absence and the level of SVG rendering are from README and source skimming; the project is young (4 GitHub stars at the time), so these may change quickly.
5. FontStashSharp licence and its HarfBuzz integration details were not re-read beyond the README.
6. Typography (LayoutFarm): licence is reported NOASSERTION by GitHub; per-folder licences not read.
7. HarfBuzzSharp.NativeAssets.WebAssembly: Emscripten version versus the one used by .NET 11 Mono WASM; whether it links under `NativeFileReference` with Mono AOT in a worker.
8. FreeTypeSharp: no WebAssembly binary found; cost of building FreeType for Emscripten not measured.
9. Managed UAX #9 and UAX #14 implementations: AOT, trim and WASM status of Unicode.Bidi and of the Avalonia files; Avalonia header says Apache-2.0 while the repository is MIT (per-file licence interplay not analysed). ICU4N status (reported alpha, old).
10. UAX #9, #14, #29 and UTS #51 and CLDR plural rules (TR35) pages: not fetched in full; Unicode version shipped inside .NET 11 not found (Microsoft says only "latest").
11. Invariant mode casing: the runtime doc says ASCII-only casing; later releases are reported to do full simple case mapping. The conflict was not resolved.
12. Hybrid globalization on the browser (Mono WASM) in .NET 11: Apple documented; the browser status page returned 404 in v9, v10 and v11 docs trees and was not confirmed.
13. NativeAOT with system ICU or invariant mode: described from the runtime documentation; not run.
14. MessageFormat.NET and SmartFormat: trimmability and reflection claims come from source reading in a downloaded tarball, not from a published AOT test; the exact versions are in NuGet and were not re-read for this note.
15. Noto Color Emoji: whether current distribution builds use COLRv1 in addition to CBDT/CBLC.
16. Slug: licence of the reference shader repository (one blog says MIT, not confirmed); Slug-style techniques in managed code were not researched.
17. Lines-of-code or time estimates for a managed GSUB/GPOS implementation: no primary source; none given.
18. SharpMSDF and Remora.MSDFGen maintenance status and AOT behaviour.
19. FreeType `FT_RENDER_MODE_SDF` (stated as available since 2.11 from memory; the FreeType render-mode page was not fetched), FreeType handling of sbix and CBDT through `FT_LOAD_COLOR`, and the licences of MessageFormat.NET, SmartFormat and Fluent.Net (MIT, MIT and unverified respectively; licence files were not re-read).
