# DotNetGE.Stress3D.Cases.Host

The CoreCLR and NativeAOT host of the 3D stress demo's Case suite (ADR 0020, ADR 0044): runs `DotNetGE.Stress3D.Cases` and prints the Case events (`--case`, `--list`, `--capability`, `--expect-count`, `--seed`).

- Role: the same thin host every suite has; it discovers nothing of its own.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Stress3D.Cases`, `DotNetGE.Testing.Cases`
