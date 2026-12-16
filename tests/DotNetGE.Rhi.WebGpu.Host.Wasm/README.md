# DotNetGE.Rhi.WebGpu.Host.Wasm

The Mono WASM host that runs the RHI Conformance Suite on the browser WebGPU Backend in headless Chromium (acceptance of the Browser Backend ticket). The suite runs inside the Mono runtime in a Web Worker with a `WebGpuBackend` over `BrowserExecutor`; the executor and the real `GPUDevice` live on the page's main thread (`src/Rhi.WebGpu/js`), joined by a message port (Frames out) and a shared completion ring (Completion Records back), so a Case that reads a result can block until the GPU has answered. `main.mjs` serves the published app, the JavaScript sources and this directory on a loopback port with the cross-origin isolation headers that ring needs, opens `index.html` in chrome-headless-shell (the pinned Oracle of ADR 0027, fetched by `build oracles`; `DOTNETGE_CHROME` overrides it, and outside CI an installed Edge or Chrome is used as a last resort) and relays the NDJSON the page posts. The browser's own errors (a rejected pipeline, a validation error, a lost device) are not Device diagnostics, so `Program.cs` prints each Backend's `Errors` after the run and fails if there were any.

Three suites run through it (`eng/case-counts.json`, WASM only):

- `Rhi.WebGpu`: the whole RHI Conformance Suite, the API-semantics Cases and the result Cases, on the browser Backend.
- `Rhi.WebGpu.Triangle`: the full-viewport draw Case alone (`--case`), the acceptance check that a triangle renders in headless Chromium, with the expected count still the whole suite's.
- `Rhi.WebGpu.Executor`: the JavaScript half's own Cases in `executor-cases.mjs` (`--executor`), which run under Node against the fake device of `fake-device.mjs`: Completion Record golden bytes, the executor, both bridges and the ring, the Boot Manifest check and the Worker Host's handling of its failures.

The placement of the executor on the page's own thread (the fallback of ADR 0006) cannot block, so the Backend never waits there; `createSameThreadBridge` is covered by the executor Cases, not by a Chromium run.

- Role: the Mono WASM host of ADR 0006, ADR 0020 and ADR 0027 for the browser Backend.
- Ships: no, repo-only. Not in `DotNetGE.slnx`: the `cases` lane of `eng/Build` publishes it, so a plain build never needs the browser-wasm runtime pack.
- Run by hand: `dotnet publish tests/DotNetGE.Rhi.WebGpu.Host.Wasm -c Release -o out`, then `node tests/DotNetGE.Rhi.WebGpu.Host.Wasm/main.mjs out/wwwroot [--case NAME] [--list]`, or `node tests/DotNetGE.Rhi.WebGpu.Host.Wasm/main.mjs out/wwwroot --executor` for the JavaScript Cases.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Rhi`, `DotNetGE.Rhi.WebGpu`
