# DotNetGE.Platform.Headless

The headless Platform Layer: virtual clock, no window.

- Layer: `src/` (runtime).
- ADRs: 0016, 0020 (see `docs/adr/`).
- Target: net11.0.
- Implemented (engine-v1-build/06): `HeadlessPlatformLayer`, a purely managed reference layer. Its clock is virtual and advances only through `Step`, so a run depends on nothing but the steps and the scripted input (`ScriptInput`, `ScriptText`, `Resize`). It records the Game's Platform Commands, `Run` returns at once, and the Game thread is whichever thread calls `Step`. The API is Unstable (ADR 0030).
- Implemented (engine-v1-build/11): two Content Areas for the Asset Service, `MemoryContentArea` (files held in memory, reads that finish after a chosen number of polls, a log of every read) and `DirectoryContentArea` (a real directory served by file name only, never by path, with reads on the thread pool that are polled and never block the Game thread). Both are Unstable.
- Start-up presenter (ADR 0022, engine-v1-build/16): the layer implements `IStartupPresenter`, whose `Present` throws a `StartupFailedException` carrying the Reason Code and detail.
- Also implemented (engine-v1-build/10): the lifecycle of ADR 0033 (`Suspend` runs the one final `Suspending` Frame and stores its Storage writes, `Step` returns false while suspended with the clock still moving, `Resume` leads the next Frame with a `Resumed` event, a zero-size Surface is allowed) and both Storage Areas in memory with atomic replace and a completion event per request (`ReadStored` and `FailNextStorageWrite` let a test look at and break the storage). It passes the Platform Layer Conformance Suite (`tests/DotNetGE.Platform.Headless.Conformance.Host`).
- Replay (engine-v1-build/09, ADR 0020): `HeadlessPlatformLayer.Play` runs one recorded Frame with its request and input verbatim (clock, Surface and lifecycle follow the request), and `RecordingReplayer.Replay` restores the start state, plays every Frame and compares the recorded Platform Commands and World-hash checkpoints, stopping at the first mismatch with a `ReplayMismatch` (Frame index, kind, expected and actual hash). Recordings written by an older record-type version replay. Unstable.
- Input (engine-v1-build/14, ADR 0031, ADR 0033): `ScriptInput` carries the new event kinds (gamepad connect, disconnect, button and axis, touch down, move, up and cancel, pointer delta, pointer-lock changes), `SetPhysicalDpi` sets the display density the Surface reports (the Surface generation does not change), and the layer answers a pointer-lock Platform Command with a `PointerLockChanged` event in the next Frame (it always grants) and records rumble commands with the other Platform Commands. Unstable.
- Tests: `tests/DotNetGE.Platform.Headless.Cases` (run on CoreCLR, NativeAOT and Mono WASM) covers the Game host through this layer.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`
