# DotNetGE.Platform.Browser

The browser Platform Layer: C# plus the Shim, Worker Host and Command Stream executor JS.

- Layer: `src/` (runtime).
- ADRs: 0006, 0016, 0021, 0022 (see `docs/adr/`).
- Target: net11.0 (runs on Mono WASM in the browser; `BrowserPlatformLayer` itself is pure managed code and also runs on CoreCLR and NativeAOT).
- C#: `BrowserPlatformLayer` implements `IPlatformLayer` over the binary protocol (`BrowserProtocol`, `InputMessageCodec`, `ShimMessageCodec`, `PlatformCommandCodec`): input posted at event time is batched into each Frame, recorded Platform Commands go back as one message per Frame, and Storage completes asynchronously. `BrowserHost` is the only JS interop (`JSImport` and `JSExport`, the Browser family of ADR 0029).
- JavaScript (`js/`, ES modules, packed in the `dotnetge-browser/` folder of the package): `shim.mjs` (DOM events, Surface, visibility, Start-up Failure page, worker or same-thread placement), `worker.mjs` and `worker-host.mjs` (the versioned handshake, runtime boot, frame loop), `host-imports.mjs`, `storage.mjs` (IndexedDB and memory Storage), `protocol.mjs` and `keymap.mjs`.
- Launcher publish (`build/`, `launcher/`, packed as MSBuild props and targets plus `dotnetge-browser/launcher`): a project with `<DotNetGEBrowserLauncher>true</DotNetGEBrowserLauncher>` on `Microsoft.NET.Sdk.WebAssembly` gets `browser-wasm`, invariant globalization, a single-threaded runtime and Mono AOT in Release (the `wasm-tools` workload). Publishing copies the JavaScript to `wwwroot/dotnetge-browser`, adds `index.html` and `dotnetge-boot.mjs` (loads the Boot Manifest, starts the Shim) and writes `dotnetge.boot-manifest.json` from the const the Launcher Generator emitted. The `browser` lane of `eng/Build` publishes `tests/DotNetGE.Launcher.Browser.Smoke` this way, runs it in headless Chromium and checks `eng/browser-budget.json`.
- Wire vectors in `tests/DotNetGE.Platform.Browser.Cases/wire-vectors.json` pin the protocol for both languages.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`
