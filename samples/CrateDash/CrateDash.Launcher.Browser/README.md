# CrateDash.Launcher.Browser

The browser Launcher of Crate Dash (ADR 0006, ADR 0029): the Game started by `BrowserHost.Start` and published with Mono AOT.

- Role: `<Name>.Launcher.Browser`. Every thirtieth Frame it puts `crate-dash:frame:N:tick:T` in the window title (N the Frame, T the Hero's round clock); `driver.mjs` reads it back, which proves that the Frame loop, the rules and the physics all run in the published build. A player's keys and the HUD's button reach the Game through the Shim like any other input.
- The `crate-dash` lane of `eng/Build` publishes it, runs `main.mjs` (a static host for the published `wwwroot` and the driver page, started in headless Chromium, derived from the Smoke Launcher's) in both Game placements, and applies the bundle and linear-memory budget of `eng/browser-budget.json`.
- It links no Rhi Backend and no audio Backend, for two named reasons: nothing can present a Frame yet (the Graphics Service is not implemented and the engine's shaders are not precompiled for a published Launcher), so it gets no Boot Manifest and the boot module skips the GPU check; and the `Platform.Browser` worker host registers only the `dotnetge-host` module imports, with no hook for the `dotnetge-audio` module and the page-side engine that `WebAudioBackend` needs, so the browser Game is silent. The picture and the sound are checked offline (see `samples/CrateDash/README.md`). It is a local Game, not a Network Client; the Network Client is covered by the Server's self-test and the sample's Cases.
- The build assets of `DotNetGE.Platform.Browser` (`src/Platform.Browser/build`) are imported from source, the way a NuGet consumer gets them from the package.
- Ships: no, repo-only. Not in `DotNetGE.slnx`: the lane publishes it, so a plain build never needs the `wasm-tools` workload (`dotnet workload install wasm-tools`) and a pinned chrome-headless-shell (`build oracles fetch`). On a developer machine the lane skips loudly when either is missing; in CI it fails.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `CrateDash.Game`, `DotNetGE.Platform.Browser`
