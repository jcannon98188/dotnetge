# DotNetGE.Launcher.Browser.Smoke

The browser Launcher that the `browser` lane of `eng/Build` publishes with Mono AOT and runs in headless Chromium (tickets 28 and 29, ADR 0006, ADR 0022, ADR 0027, ADR 0029). It is the smallest real `<Name>.Launcher.Browser`: a Game with one System that sets the window title every thirty Frames, started by `BrowserHost.Start`, with two Requirements declared as assembly attributes (an optional `depth-clip-control` Feature and a `maxBindGroups` limit of 4) so the Launcher Generator computes a Boot Manifest the publish has to carry.

What the lane checks about the published build:

- It loads and runs in the pinned chrome-headless-shell (SwiftShader, no cross-origin isolation headers) in both Game placements, the Web Worker and the same-thread fallback: `smoke.mjs` boots it through the published `dotnetge-boot.mjs` exactly as `index.html` does, checks that the Boot Manifest is published, that Frames keep running and that Platform Commands reach the page.
- The memory budget of `eng/browser-budget.json` holds: the bundle bytes of the publish and the linear-memory high-water mark the Worker Host reports.
- The check fails what exceeds the budget: the same build run with `--allocate-mib 96` against a lowered budget must fail DNGE0411, and a bundle one byte over its budget must fail DNGE0410.

The publish uses the build assets of `DotNetGE.Platform.Browser` (`src/Platform.Browser/build`), imported from source here the way a NuGet consumer gets them from the package: they select `browser-wasm`, turn on AOT in Release, and copy the Shim, Worker Host, `index.html`, `dotnetge-boot.mjs` and `dotnetge.boot-manifest.json` into `wwwroot`.

- Role: the browser Launcher under test; ADR 0006, ADR 0022, ADR 0027 and ADR 0029 for the lane and the budgets.
- Ships: no, repo-only. Not in `DotNetGE.slnx`: the lane publishes it, so a plain build never needs the `wasm-tools` workload.
- Needs the `wasm-tools` workload (`dotnet workload install wasm-tools`) and the pinned chrome-headless-shell (`build oracles fetch`). On a developer machine the lane skips loudly when either is missing; in CI it fails.
- Run by hand: `build browser`, or `dotnet publish tests/DotNetGE.Launcher.Browser.Smoke -c Release -o out` then `node tests/DotNetGE.Launcher.Browser.Smoke/main.mjs out/wwwroot [--placement same-thread] [--allocate-mib N]`.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Launcher.Generators`, `DotNetGE.Platform.Browser`, `DotNetGE.Rhi`, `DotNetGE.Rhi.WebGpu`
