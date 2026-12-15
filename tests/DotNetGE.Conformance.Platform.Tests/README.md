# DotNetGE.Conformance.Platform.Tests

Tests of the Platform Layer Conformance Suite itself. They compile the source of `samples/PlatformLayer.Stub` (a callback-driven layer whose `Run` returns early) against the in-repo suite, then check that the correct layer passes every Case and that a layer with each deliberate bug fails the lifecycle or Storage Case named for it (a suite that cannot fail proves nothing).

- Role: CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0020, ADR 0021). The headless layer runs the same suite through `DotNetGE.Platform.Headless.Conformance.Host` on CoreCLR, NativeAOT and Mono WASM; the sample runs it from the packed packages.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Platform`, `DotNetGE.Core`, `MSTest`
