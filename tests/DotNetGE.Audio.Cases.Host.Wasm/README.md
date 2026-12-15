# DotNetGE.Audio.Cases.Host.Wasm

The Mono WASM host for the Audio Cases: the same `Program.cs` as `DotNetGE.Audio.Cases.Host`, published for `browser-wasm` and run under Node by its own `main.mjs`.

- Role: the Mono WASM host of ADR 0020 and ADR 0027 for the Audio suite.
- Ships: no, repo-only. Not in `DotNetGE.slnx`: the `cases` lane of `eng/Build` publishes it, so a plain build never needs the browser-wasm runtime pack.
- Run by hand: `dotnet publish tests/DotNetGE.Audio.Cases.Host.Wasm -c Release -o out`, then `node tests/DotNetGE.Audio.Cases.Host.Wasm/main.mjs out/wwwroot`.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Audio.Cases`, `DotNetGE.Testing.Cases`
