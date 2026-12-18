# DotNetGE.Stress3D.Cases.Host.Wasm

The Mono WASM host of the 3D stress demo's Case suite (ADR 0020, ADR 0044): runs `DotNetGE.Stress3D.Cases` under Node and prints the Case events, so the Game's rules, the bench arithmetic and the Recording are checked on the runtime the browser Launcher uses.

- Role: the same thin host every suite has.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Stress3D.Cases`, `DotNetGE.Testing.Cases`
