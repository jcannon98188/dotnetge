# DotNetGE.Text.Rendering.Cases.Host.Wasm

The Mono WASM host for the text rendering Cases: the same `Program.cs` as `DotNetGE.Text.Rendering.Cases.Host`, published for `browser-wasm` and run under Node by `main.mjs`.

- Role: the Mono WASM host of ADR 0020 and ADR 0027 for the text rendering suite.
- Ships: no, repo-only. Not in `DotNetGE.slnx`: the `cases` lane of `eng/Build` publishes it, so a plain build never needs the browser-wasm runtime pack.
- Run by hand: `dotnet publish tests/DotNetGE.Text.Rendering.Cases.Host.Wasm -c Release -o out`, then `node tests/DotNetGE.Text.Rendering.Cases.Host.Wasm/main.mjs out/wwwroot`.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Text.Rendering.Cases`, `DotNetGE.Testing.Cases`
