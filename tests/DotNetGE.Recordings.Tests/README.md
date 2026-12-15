# DotNetGE.Recordings.Tests

CoreCLR-only tests of the Recording recorder and the committed Recording corpus.

- Role: MSTest on Microsoft.Testing.Platform (ADR 0020, ADR 0021). The recorder (`FrameRecorder`) is a dev tool compiled only where `DOTNETGE_RECORDER` is defined, which is every configuration but Release, so the recorder tests are compiled out of a Release run of this project. `ReleaseBuildTests` builds `src/Core` in Release into a temporary folder and checks, from its metadata, that the recorder is absent and the Recording format and replay input are not.
- The corpus: `CorpusGenerator` makes the Recordings of `tests/recordings/game` with the real recorder from scripted sessions on the headless layer's virtual clock, plus one legacy Recording written by `LegacyFormat`, an independent writer of Frame record version 1. `CorpusTests` fails when the committed files differ from what the generator makes; after a deliberate change run `DOTNETGE_UPDATE_RECORDINGS=1 dotnet test --project tests/DotNetGE.Recordings.Tests` and commit the new files. The corpus is replayed as regression tests by the portable Cases in `DotNetGE.Recordings.Cases`, on every host.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Platform.Headless`, `DotNetGE.Recordings.Cases`, `MSTest`
