# DotNetGE.Platform.Browser.Cases.Host.Wasm

The Mono WASM host for the browser wire-format Cases: the same `Program.cs` as `DotNetGE.Platform.Browser.Cases.Host`, published for `browser-wasm` and run under Node by `main.mjs` (which reuses the Smoke host's launcher).

- Role: the Mono WASM host of the `Platform.Browser.Wire` suite (ADR 0020, ADR 0027).
- Ships: no, repo-only. Not in `DotNetGE.slnx`: the `cases` lane of `eng/Build` publishes it, so a plain build never needs the browser-wasm runtime pack.
- Run by hand: `dotnet publish tests/DotNetGE.Platform.Browser.Cases.Host.Wasm -c Release -o out`, then `node tests/DotNetGE.Platform.Browser.Cases.Host.Wasm/main.mjs out/wwwroot`.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Platform.Browser.Cases`, `DotNetGE.Testing.Cases`
