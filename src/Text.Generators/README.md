# DotNetGE.Text.Generators

Source generators for Text. Today that is one: the Unicode data generator.

- Layer: `src/` (runtime package, delivered as an analyzer beside `Text`).
- ADRs: 0015, 0029 (see `docs/adr/`).
- Target: netstandard2.0.
- Reference it as an analyzer: `<ProjectReference Include="..." OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`, and give the consumer the UCD files as `AdditionalFiles`.
- `UnicodeDataGenerator` reads the pinned UCD files (`UnicodeData`, `LineBreak`, `EastAsianWidth`, `BidiBrackets`, `DerivedBidiClass`, `GraphemeBreakProperty`, `WordBreakProperty`, `emoji-data`, `DerivedCoreProperties`) and emits `UnicodeData.g.cs`: the property enums and a two-stage lookup of one packed word per code point, plus the bracket pair list. The Unicode version is therefore ours and identical on every host (ADR 0015). With none of the files present it emits nothing.
- Diagnostics: `DNGETX001` (a UCD file is missing, is not the pinned Unicode version, or has a line the generator cannot read).
- The parsing and emitting logic is `UcdTables`, a pure function of the file texts.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `Microsoft.CodeAnalysis.CSharp`
