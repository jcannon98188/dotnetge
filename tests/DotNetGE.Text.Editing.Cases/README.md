# DotNetGE.Text.Editing.Cases

The Cases of the text edit model (`src/Text/Editing`, ADR 0026), portable on CoreCLR, NativeAOT and Mono WASM.

- Layer: `tests/`.
- ADRs: 0020, 0026.
- `ChromiumDifferentialCases` replays the hand-written and seeded random operation sequences recorded from headless Chromium `contenteditable` (`tests/recordings/text-edit/text-edit.out.html`, made by `eng/oracles/text-edit/make-page.mjs` and `oracles record text-edit`) and requires the caret, selection and text to match after every operation, over the same Lato Regular text laid out in the same width. The deviations are two rules in `allowlist.json`, each with a reason; after an allowlisted step the replay resyncs to Chromium's state so one difference does not hide later ones. A Case fails when a rule matches nothing any more.
- `UndoRedoCases` runs random edit sequences against a snapshot-stack reference and checks the coalescing, the caps and the undo and redo of values with spans.
- `EditModelCases` holds the known answers for word movement and delete, grapheme delete, the span rules and hard breaks.
- The font (`fonts/lato-regular`, from `oracles fetch`) is embedded; a host without it skips the Cases that need it.
- Not covered: right-to-left caret movement (the Text Layout is left-to-right only), and Composition and the clipboard, which belong to the GUI Service.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`, `DotNetGE.Text`
