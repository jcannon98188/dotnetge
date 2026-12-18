# DotNetGE.Stress3D.Tests

CoreCLR-only tests of the 3D stress demo's recorded session (showcase-demos ticket 14, ADR 0020, ADR 0044).

- Role: MSTest on Microsoft.Testing.Platform. `CorpusGenerator` records the sample's session with the real recorder (`FrameRecorder`, compiled only where `DOTNETGE_RECORDER` is defined: every configuration but Release) from a scripted run on the headless layer's virtual clock. `CorpusTests` fails when the committed `tests/recordings/stress-3d/stress-3d-session.dnrec` differs from what the generator makes, keeps it under its size budget and checks that the recorder's bytes equal the Cases' independent capture. After a deliberate change run `DOTNETGE_UPDATE_RECORDINGS=1 dotnet test --project tests/DotNetGE.Stress3D.Tests` and commit the new file.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Platform.Headless`, `DotNetGE.Stress3D.Cases`, `MSTest`, `Stress3D.Game`
