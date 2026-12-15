# Unicode algorithms

Unicode 17.0.0, in managed code, over data generated from the pinned files in `ucd/` (ADR 0015). The same code and the same data run on CoreCLR, NativeAOT and Mono WASM, and the Unicode conformance files are the exact Oracle (ADR 0020, ADR 0026).

| Entry point | Algorithm | Conformance file |
| --- | --- | --- |
| `Segmentation.GraphemeBoundaries` | UAX #29 extended grapheme clusters (GB1 to GB999, with GB9c and GB11) | `GraphemeBreakTest.txt` |
| `Segmentation.WordBoundaries` | UAX #29 default word boundaries (WB1 to WB999; no dictionary segmentation in V1) | `WordBreakTest.txt` |
| `Segmentation.LineBreaks` | UAX #14 line breaking (LB1 to LB31, untailored) | `LineBreakTest.txt` |
| `BidiParagraph` | UAX #9 bidirectional algorithm up to rule L2 (P2 to I2, L1, L2; L3 and L4 are for the shaper and renderer) | `BidiTest.txt`, `BidiCharacterTest.txt` |

The suite is `tests/DotNetGE.Text.Unicode.Cases`.

## Pinned UCD sources (version 17.0.0)

Fetched from `https://www.unicode.org/Public/17.0.0/ucd/` and checked in unchanged. The generator checks each file's version header (`UnicodeData.txt` has none, so its hash is its pin). To move to another Unicode version, replace the files, update the hashes below and in `eng/oracles/manifest.json`, and expect the conformance Cases to say what changed.

| File | SHA-256 |
| --- | --- |
| `ucd/UnicodeData.txt` | `2e1efc1dcb59c575eedf5ccae60f95229f706ee6d031835247d843c11d96470c` |
| `ucd/LineBreak.txt` | `e6a18fa91f8f6a6f8e534b1d3f128c21ada45bfe152eb6b1bcc5e15fd8ac92e6` |
| `ucd/EastAsianWidth.txt` | `ea7ce50f3444a050333448dffef1cadd9325af55cbb764b4a2280faf52170a33` |
| `ucd/BidiBrackets.txt` | `dadbaf38a0d0246e5b805bf8725cb81b7c621f93d030595635f5ba2c2f179428` |
| `ucd/DerivedBidiClass.txt` | `4867b4b7f0731ed1bfcd34cc6251211ff1542541fce0734b6fbda139ee80b3a4` |
| `ucd/GraphemeBreakProperty.txt` | `d6b51d1d2ae5c33b451b7ed994b48f1f4dc62b2272a5831e7fd418514a6bae89` |
| `ucd/WordBreakProperty.txt` | `72274cac1e6b919507db35655c3e175aa27274668a1ece95c28d2069f2ad9852` |
| `ucd/emoji-data.txt` | `2cb2bb9455cda83e8481541ecf5b6dfda66a3bb89efa3fa7c5297eccf607b72b` |
| `ucd/DerivedCoreProperties.txt` | `24c7fed1195c482faaefd5c1e7eb821c5ee1fb6de07ecdbaa64b56a99da22c08` |
