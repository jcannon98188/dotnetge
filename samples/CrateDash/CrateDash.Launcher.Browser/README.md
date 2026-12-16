# CrateDash.Launcher.Browser

The browser Launcher of Crate Dash (ADR 0006, ADR 0029): the Game started by `BrowserHost.Start` and published with Mono AOT.

- Role: `<Name>.Launcher.Browser`. Every thirtieth Frame it puts `crate-dash:frame:N:tick:T` in the window title (N the Frame, T the Hero's round clock); `driver.mjs` reads it back, which proves that the Frame loop, the rules and the physics all run in the published build. A player's keys and the HUD's button reach the Game through the Shim like any other input.
- The `crate-dash` lane of `eng/Build` publishes it, runs `main.mjs` (a static host for the published `wwwroot` and the driver page, started in headless Chromium, derived from the Smoke Launcher's) in both Game placements, and applies the bundle and linear-memory budget of `eng/browser-budget.json`.
- It links no Rhi Backend and no audio Backend yet, so it gets no Boot Manifest, the boot module skips the GPU check, and this build draws nothing and is silent. The reasons that held it back are gone: the Graphics Service presents to a browser canvas through the WebGPU Backend, the engine's shaders are precompiled (`DotNetGE.EngineShaders`), and the `Platform.Browser` worker host loads the `dotnetge-webgpu` and `dotnetge-audio` worker extensions a Launcher publishes. `tests/DotNetGE.Launcher.Browser.Canvas` is the Launcher that does it (a Game seen and heard in headless Chromium, lane `browser`); wiring CrateDash the same way is the follow-up. The picture and the sound are checked offline (see `samples/CrateDash/README.md`). It is a local Game, not a Network Client; the Network Client is covered by the Server's self-test and the sample's Cases.
- The build assets of `DotNetGE.Platform.Browser` (`src/Platform.Browser/build`) are imported from source, the way a NuGet consumer gets them from the package.
- Ships: no, repo-only. Not in `DotNetGE.slnx`: the lane publishes it, so a plain build never needs the `wasm-tools` workload (`dotnet workload install wasm-tools`) and a pinned chrome-headless-shell (`build oracles fetch`). On a developer machine the lane skips loudly when either is missing; in CI it fails.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `CrateDash.Game`, `DotNetGE.Platform.Browser`
