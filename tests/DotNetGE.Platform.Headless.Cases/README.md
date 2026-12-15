# DotNetGE.Platform.Headless.Cases

The headless-seam suite: whole Games driven through the headless Platform Layer, tested through the public API only.

- Role: ADR 0020's headless Platform Layer seam. A `Game` is advanced by `HeadlessPlatformLayer.Step` on the virtual clock and observed through what its Systems did, the Platform Commands it recorded and the time it reported. Runs on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Platform.Headless.Cases.Host` and `.Host.Wasm`).
- `Probe` is a test Game with one System per Phase that appends a token to a trace (`S` Startup, `I` Input, `F` FixedUpdate, `U` Update, `R` Render, `X` Shutdown), so a Frame's behaviour is a string.
- Covers: N Frames deterministically on the virtual clock, the Fixed Update catch-up cap invariant, a non-blocking `Run` with the Game thread being whichever thread calls `Frame`, two Worlds in one Game, the lifecycle (`LifecycleCases`: the final `Suspending` Frame, no Frames while suspended, `Resumed`, the zero-size Surface) and the Storage Areas (`StorageCases`: completion events, atomic replace, reads, the final Frame's writes). `Recorder` is a Game that records every Frame it is handed.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Platform.Headless`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Platform.Headless`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
