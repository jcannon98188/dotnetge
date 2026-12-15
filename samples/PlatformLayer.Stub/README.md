# PlatformLayer.Stub

An out-of-tree Platform Layer, written the way a layer author outside this repo would write one, and run through the shipped Platform Layer Conformance Suite. It is a stub: no window, no real disk. What it shows is the shape.

- It is callback-driven: `Run` attaches the Game and returns at once, and the (fake) operating system calls `OnVsync`, `OnSuspend`, `OnResume` and `OnSurfaceChanged`. That is the browser and mobile shape (ADR 0016, ADR 0033).
- It builds from the packed `DotNetGE.*` packages only: this directory has its own `Directory.Build.props`, `Directory.Packages.props` and `nuget.config`, so nothing is inherited from the engine's repo, and `nuget.config` points at the local feed that the dry-run release lane writes to `artifacts/release/feed`. Restore goes into `obj/packages`, never the global NuGet cache.
- `StubHarness` is the one piece of glue the suite needs: it fires the callbacks and exposes the layer's storage, the way every layer author wires up `IPlatformLayerHarness`.
- `StubDefects` are deliberate bugs. `--verify-defects` runs the suite against a correct layer (all Cases pass) and then against a layer with each bug (the named lifecycle or Storage Case must fail).

Run it, after `build release` has filled the feed (the `ci` lane does this and then runs the sample):

```
dotnet restore samples/PlatformLayer.Stub --source artifacts/release/feed
dotnet run --project samples/PlatformLayer.Stub --no-restore
dotnet run --project samples/PlatformLayer.Stub --no-restore -- --verify-defects
dotnet run --project samples/PlatformLayer.Stub --no-restore -- --defect NoFinalFrame
```

- Role: the AC2 and AC3 evidence for the Platform Layer Conformance Suite, and the template for an out-of-tree layer.
- Ships: no, repo-only. Not in `DotNetGE.slnx`: the sample lane of eng/Build builds it against the packed packages.
- Adding a package edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Platform`
