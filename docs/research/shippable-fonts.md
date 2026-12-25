# Fonts that could ship in an optional DotNetGE NuGet package

Researched 2026-12-24. Sizes, tables, character maps, name records and pixel grids were measured from font files downloaded from each project's own repository or release. "Loads" verdicts come from reading the engine's code and the files' tables; no font was run through the engine. This is not legal advice.

## Recommendation

- **Sans: Noto Sans** (static TTF, four faces, 2.42 MiB). No Reserved Font Name, TrueType outlines (so the baker can subset it), wide Latin, Greek and Cyrillic coverage, and script companions in the same family for Arabic, Hebrew and Thai. If package size matters more, use **Open Sans** (four faces, 587 KiB, also has Hebrew).
- **Pixel: Tiny5** (static TTF, 8 px, four faces). No Reserved Font Name, TrueType outlines, Latin, Vietnamese, Greek, Cyrillic and Hebrew. The upright faces sit on the 8 px grid; the italics do not (see below). It is very small (5 px letters); **Departure Mono** (11 px, one face) is the larger-type alternative.

## What the engine can load

| Item | Accepted | Not accepted |
| --- | --- | --- |
| Container | sfnt version `0x00010000`, `OTTO`, `true`; TrueType/OpenType collections ([FontFace.cs](../../src/Text/Fonts/FontFace.cs)) | WOFF and WOFF2: the baker rejects them ([FontSubsetter.cs](../../tools/Content.Build/FontSubsetter.cs), `FontImporter`) |
| Outlines | `glyf`/`loca`, simple and composite (depth 8, 64 components) ([GlyphOutlineReader.cs](../../src/Text/Fonts/GlyphOutlineReader.cs)); `CFF ` version 1, including CID-keyed ([CffOutlines.cs](../../src/Text/Fonts/CffOutlines.cs)) | `CFF2` (the tag is never read, so glyphs come out empty with no error); CFF `seac` accents |
| Variable fonts | The `glyf` default instance only | `fvar`/`gvar` are ignored: no axis can be chosen |
| Character map | formats 0, 4, 6, 12, 13, and 14 for variation sequences | other formats |
| Layout | `GDEF`, `GSUB`, `GPOS` | `kern`, `morx`, `kerx`, `trak`; a font that kerns only through `kern` draws unkerned |
| Bitmap and colour glyphs | none | `EBDT`, `CBDT`, `sbix`, `COLR` ([README](../../src/Text/README.md)) |

Limits that affect which scripts are worth shipping ([src/Text/README.md](../../src/Text/README.md)):

- The shaper refuses Indic, Khmer, Myanmar, **Hangul** and Universal Shaping Engine scripts with `NotSupportedException`. Korean coverage in a font is unusable today.
- Text layout does not reorder right-to-left runs, so Hebrew and Arabic shape but do not yet lay out correctly.
- ADR 0015 says CFF2 is in scope; the parser does not implement it yet.
- Pixel fonts: the bitmap atlas rasterises unhinted with anti-aliasing and rounds the pen to whole pixels ([TextQuads.cs](../../src/Text/Layout/TextQuads.cs)). Expect crisp output only at whole multiples of the native size in physical pixels, so display scaling matters.

## Licence obligations

### SIL Open Font License 1.1 (most candidates)

From the licence text shipped by each project (for example [Inter's](https://github.com/rsms/inter/blob/master/LICENSE.txt)) and the [OFL FAQ](https://openfontlicense.org/ofl-faq/):

- The fonts may be bundled, redistributed and sold with software. They may not be sold by themselves.
- Every copy must carry the copyright notice and the licence. The FAQ says an app must include at least "the copyright statement, the license notice and the license text".
- The fonts stay under the OFL; they cannot be relicensed with the engine. The copyright holders' names may not be used to promote a modified version.
- **Subsetting is modification** (FAQ 2.6). It is permitted, but it "would not normally allow the use of RFNs" (Reserved Font Names). Format conversion is normally modification too (FAQ 2.2); see also [Webfonts and RFNs](https://openfontlicense.org/webfonts-and-reserved-font-names/).

What this means for this engine:

- With default coverage, `FontImporter` bakes a single font byte for byte. With a declared coverage it rewrites `glyf`, `loca` and `cmap` and keeps the `name` table ([FontSubsetter.cs](../../tools/Content.Build/FontSubsetter.cs)). For an RFN font, a game that distributes that output ships a Modified Version under the reserved name. The same question applies to extracting one face from a collection.
- **So prefer fonts with no RFN**, because users of the package will subset them.
- CFF fonts are not subset; they bake whole.
- The package should contain each font's `OFL.txt`, copy it to the game's output, and declare `OFL-1.1` next to the engine's own licence in the package licence expression.

### Other licences

- **MIT** (Cozette): include the copyright and permission notice. No renaming rule.
- **Bitstream Vera and Arev terms** (DejaVu, [LICENSE](https://github.com/dejavu-fonts/dejavu-fonts/blob/master/LICENSE)): include the copyright, trademark and permission notices; a modified font must be renamed so that it contains neither "Bitstream" nor "Vera" (Arev glyphs: neither "Tavmjong Bah" nor "Arev"); not to be sold by itself.

## Sans candidates

"4 faces" means Regular, Bold, Italic and Bold Italic exist as separate files. All sizes are per face, Regular first. All load unless noted.

| Font | Licence and RFN | Coverage | Size | Bold / italic | Outlines measured |
| --- | --- | --- | --- | --- | --- |
| [Noto Sans](https://github.com/notofonts/latin-greek-cyrillic) 2.015 ([files](https://github.com/notofonts/notofonts.github.io/tree/main/fonts/NotoSans/hinted/ttf)) | OFL, no RFN | 2965 characters: Latin, Vietnamese, Greek, Cyrillic | 607 KiB; 4 faces 2.42 MiB | yes / yes | TTF |
| [Open Sans](https://github.com/googlefonts/opensans) 3.003 (`fonts/ttf`) | OFL, no RFN | 1010: Latin, Vietnamese, Greek, Cyrillic, Hebrew | 144 KiB; 4 faces 587 KiB | yes / yes | TTF |
| [Inter](https://github.com/rsms/inter) 4.1 | OFL, no RFN | 2852: Latin, Vietnamese, Greek, Cyrillic | TTF 402 KiB; 4 faces 1.60 MiB. OTF 595 KiB | yes / yes | TTF, CFF, variable TTF (default 400) |
| [Roboto](https://github.com/googlefonts/roboto-3-classic) 3.016 (`web/static`) | OFL, no RFN | 927: Latin, Vietnamese, Greek, Cyrillic (`unhinted/static` has 2796 at 387 KiB) | 154 KiB; 4 faces 627 KiB | yes / yes | TTF |
| [Source Sans 3](https://github.com/adobe-fonts/source-sans) 3.052 | OFL, **RFN "Source"** | 1614: Latin, Vietnamese, Greek, Cyrillic | TTF 421 KiB (italics 310 KiB). OTF 327 KiB | yes / yes | TTF, CFF; the VF OTF is variable CFF, presumably `CFF2`, which **would not load** |
| [IBM Plex Sans](https://github.com/IBM/plex) 3.006 | OFL, **RFN "Plex"** | 951: Latin, Vietnamese, Greek, Cyrillic | TTF 203 KiB; OTF 138 KiB | yes / yes | TTF, CFF |
| [Fira Sans](https://github.com/mozilla/Fira) 4.106 | OFL, no RFN in the [licence](https://github.com/mozilla/Fira/blob/master/LICENSE) | 1693: Latin, Vietnamese, Greek, Cyrillic | 394 KiB; 4 faces 1.62 MiB | yes / yes | TTF |
| [Atkinson Hyperlegible](https://github.com/googlefonts/atkinson-hyperlegible) 1.006 | OFL, no RFN | 342: Latin-1 and part of Latin Extended-A | 53 KiB; 4 faces 214 KiB | yes / yes | TTF |
| [DejaVu Sans](https://github.com/dejavu-fonts/dejavu-fonts) 2.37 | Bitstream Vera and Arev | 5918: Latin, Vietnamese, Greek, Cyrillic, Hebrew, Arabic | 739 KiB; other faces 621 to 689 KiB | yes / oblique | TTF; also has `kern`, ignored |
| [Lato](https://github.com/latofonts/lato-source) | OFL, **RFN "Lato"** | not measured | about 408 KiB (repository build files) | yes / yes | TTF, CFF |
| [Liberation Sans](https://github.com/liberationfonts/liberation-fonts) | OFL, **RFN** "Liberation" (also "Arimo", "Tinos", "Cousine") | not measured | not measured | not measured | not measured |

### Script companions

- [Noto Sans Arabic, Hebrew, Thai](https://github.com/notofonts/notofonts.github.io/tree/main/fonts) (TTF, OFL, no RFN): Regular is 229, 26 and 37 KiB. All load. Noto Sans Devanagari (238 KiB) parses but its text is refused by the shaper. Italic faces were not checked; these scripts normally have none.
- [Noto Sans CJK](https://github.com/notofonts/noto-cjk) ([licence](https://github.com/notofonts/noto-cjk/blob/main/Sans/LICENSE), OFL), no italics, Bold available:
  - `Sans/SubsetOTF/JP/NotoSansJP-Regular.otf`: CID-keyed CFF, 4.32 MiB, kana and 12747 Han. Should load. The baker cannot subset it.
  - `Sans/OTC/NotoSansCJK-Regular.ttc`: CFF, 18.6 MiB, 10 faces. Should load by face name.
  - `Sans/Variable/TTF/Subset/NotoSansJP-VF.ttf`: 9.15 MiB, subsettable, but **its default instance is weight 100 (Thin)**, so the engine would draw it thin. Its name record declares **RFN "Source"**.

## Pixel font candidates

"Native" is the pixel size at which the outlines sit on whole pixels, from the project's documentation and a grid measurement of the file.

| Font | Licence and RFN | Native | Coverage | Size | Bold / italic | Loads |
| --- | --- | --- | --- | --- | --- | --- |
| [Tiny5](https://github.com/Gissio/font_Tiny5) 3.003 | OFL, no RFN | 8 px (README) | 4043: Latin, Vietnamese, Greek, Cyrillic, Hebrew | 586 KiB a face | yes / yes (italics half a pixel off grid) | yes; composites of up to 54 parts, under the limit of 64 |
| [Departure Mono](https://github.com/rektdeckard/departure-mono) 1.500 | OFL, no RFN ([licence](https://github.com/rektdeckard/departure-mono/blob/main/public/assets/LICENSE); the repository root MIT file is for the site) | 11 px (README) | 1079: Latin, Greek, Cyrillic; little Vietnamese | 82 KiB | no / no | yes, CFF, so not subsettable |
| [Silkscreen](https://github.com/googlefonts/silkscreen) 1.001 | OFL, no RFN | 8 px (measured) | 226: Latin-1 mostly; capitals and small capitals only | 31 KiB a face | yes / no | yes |
| [Press Start 2P](https://github.com/codeman38/PressStart2P) 2.14 | OFL, **RFN "Press Start"** ([licence](https://github.com/codeman38/PressStart2P/blob/master/LICENSE.txt); the name record says "Press Start 2P") | 8 px (vertical coordinates; some horizontal half pixels) | 556: Latin, Greek, Cyrillic | 68 KiB | no / no | yes; no `GSUB`/`GPOS` |
| [Monocraft](https://github.com/IdreesInc/Monocraft) 4.2.1 | OFL, no RFN | 9 px (Regular, measured) | 1475: Latin, Greek, Cyrillic, Hebrew | 205 KiB (Bold 348, Italic 377) | yes / yes, but Bold and Italic are off grid | yes |
| [Cozette](https://github.com/the-moonwitch/Cozette) 1.30.0 (`CozetteVector.ttf`) | MIT | 13 px (README) | 6046: Latin, Vietnamese, Greek, Cyrillic, kana | 634 KiB (Bold 555) | yes / no | vector TTF yes; **`cozette.otb` and other bitmap formats no** |
| [Fusion Pixel](https://github.com/TakWolf/fusion-pixel-font) 2026.11.10 | OFL; the merged font declares no RFN, but one bundled source licence names **RFN "Fusion Pixel"** | 8, 10 or 12 px (separate files) | 12 px: Latin, Greek, Cyrillic, kana, 19546 Han, Hangul (38213 characters) | 3.5, 3.9, 7.0 MiB per language variant | no / no | yes (release TTFs); Hangul refused by the shaper |
| [Galmuri](https://github.com/quiple/galmuri) 2.40.4 | OFL, no RFN | 8, 10, 12, 15 px (separate files) | Galmuri11: 20965: Latin, Greek, Cyrillic, kana, 6477 Han, Hangul | 3.5 to 5.4 MiB (Galmuri11 Bold 2.5) | Galmuri11 only / no | yes; Hangul refused by the shaper |
| [Pixelify Sans](https://github.com/eifetx/Pixelify-Sans) | OFL, no RFN | **none: outlines do not sit on a grid** | 574: Latin, Greek, Cyrillic | 92 KiB a face | yes / no | yes; variable file gives weight 400 only |
| [VT323](https://github.com/phoikoi/VT323) 2.000 | OFL, no RFN | **no single whole-pixel grid found** | 568: Latin, Vietnamese | 150 KiB | no / no | yes |
| [DotGothic16](https://github.com/fontworks-fonts/DotGothic16) 1.101 | OFL, no RFN | designed as 16 px, but rounded dot shapes are off grid | 8231: Latin-1, Greek, Cyrillic, kana, 6714 Han | 1.97 MiB | no / no | yes |

Notes:

- Galmuri's README describes it as inspired by the Nintendo DS font design and says only some glyph sets are the author's own creations. Read that section before shipping it.
- Fusion Pixel merges several upstream fonts and ships their licences in a `LICENSES` folder; all of them would have to travel with the package.

## Not checked

- Rendering through the engine, and pixel-exactness on screen at each native size.
- CFF charstrings for `seac` use.
- Font families outside this list.
