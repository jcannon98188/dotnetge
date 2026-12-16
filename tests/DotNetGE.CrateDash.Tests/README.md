# DotNetGE.CrateDash.Tests

CoreCLR-only tests of the sample Game's recorded session and of hot reload (ticket 55, ADR 0020, ADR 0021).

- Role: MSTest on Microsoft.Testing.Platform. `CorpusGenerator` records the sample's session with the real recorder (`FrameRecorder`, compiled only where `DOTNETGE_RECORDER` is defined: every configuration but Release) from a scripted run on the headless layer's virtual clock. `CorpusTests` fails when the committed `tests/recordings/crate-dash/crate-dash-session.dnrec` differs from what the generator makes, keeps it under its size budget and checks that the recorder's bytes equal the Cases' independent capture. After a deliberate change run `DOTNETGE_UPDATE_RECORDINGS=1 dotnet test --project tests/DotNetGE.CrateDash.Tests` and commit the new file.
- `HotReloadTests` compile the Game's rules with Roslyn and the engine's generators into a module and drive them through the Dev Launcher's `DevHost`: an edit to the run speed and a `Reload()` mid-run keep the Hero's state and use the new speed, an unchanged module keeps the round, and damaged bytes fail the reload while the old build keeps running (ADR 0018).
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `CrateDash.Game`, `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.CrateDash.Cases`, `DotNetGE.Platform.Headless`, `DotNetGE.Tools.DevLauncher`, `Microsoft.CodeAnalysis.CSharp`, `MSTest`
