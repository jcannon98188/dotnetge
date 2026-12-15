# DotNetGE.Platform.Headless

The headless Platform Layer: virtual clock, no window.

- Layer: `src/` (runtime).
- ADRs: 0016 (see `docs/adr/`).
- Target: net11.0.
- Implemented (engine-v1-build/06): `HeadlessPlatformLayer`, a purely managed reference layer. Its clock is virtual and advances only through `Step`, so a run depends on nothing but the steps and the scripted input (`ScriptInput`, `ScriptText`, `Resize`). It records the Game's Platform Commands, `Run` returns at once, and the Game thread is whichever thread calls `Step`. The API is Unstable (ADR 0030).
- Implemented (engine-v1-build/11): two Content Areas for the Asset Service, `MemoryContentArea` (files held in memory, reads that finish after a chosen number of polls, a log of every read) and `DirectoryContentArea` (a real directory served by file name only, never by path, with reads on the thread pool that are polled and never block the Game thread). Both are Unstable.
- Start-up presenter (ADR 0022, engine-v1-build/16): the layer implements `IStartupPresenter`, whose `Present` throws a `StartupFailedException` carrying the Reason Code and detail.
- Tests: `tests/DotNetGE.Platform.Headless.Cases` (run on CoreCLR, NativeAOT and Mono WASM) covers the Game host through this layer.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`
