# DotNetGE.Platform.Browser.Conformance.Host.Wasm

The Mono WASM host that runs the browser Platform Layer in headless Chromium (acceptance of the Browser Platform Layer ticket). It links the same `BrowserHarness.cs` as `DotNetGE.Platform.Browser.Conformance.Host` but puts the real JavaScript (`src/Platform.Browser/js`: the Shim, Worker Host, storage and Command Stream executor) behind it through `JSImport` and `JSExport`. `main.mjs` serves the published app, the JavaScript sources and this directory on a loopback port, opens `index.html` in chrome-headless-shell (the pinned Oracle of ADR 0027, fetched by `build oracles`; `DOTNETGE_CHROME` overrides it, and outside CI an installed Edge or Chrome is used as a last resort) and relays the NDJSON the page posts.

Three suites run through it (`eng/case-counts.json`, WASM only):

- `Platform.Conformance.Browser`: the Platform Layer Conformance Suite with the Game in a Web Worker (the default placement).
- `Platform.Conformance.Browser.SameThread`: the same Cases with the Game on the page's own thread (`--placement same-thread`, the fallback of ADR 0006).
- `Platform.Browser.Shim`: the JavaScript Cases in `shim-cases.mjs` (`--shim`): the versioned handshake rejecting a mismatched Shim in both placements, input posted at event time, Surface and visibility, an echo Game with IndexedDB Storage, and the worker-failure fallback. An echo Game is started by running this host with the `--echo-game` argument.

A page can host only one Mono runtime on its main thread, so the Shim Cases start at most one same-thread runtime.

- Role: the Mono WASM host of ADR 0006, ADR 0020 and ADR 0027 for the browser layer.
- Ships: no, repo-only. Not in `DotNetGE.slnx`: the `cases` lane of `eng/Build` publishes it, so a plain build never needs the browser-wasm runtime pack.
- Run by hand: `dotnet publish tests/DotNetGE.Platform.Browser.Conformance.Host.Wasm -c Release -o out`, then `node tests/DotNetGE.Platform.Browser.Conformance.Host.Wasm/main.mjs out/wwwroot [--placement same-thread] [--shim] [--case NAME] [--list]`.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Platform`, `DotNetGE.Platform.Browser`, `DotNetGE.Testing.Cases`
