<img src="assets/icon.svg" width="64" height="64" alt="">

# DotNetGE

Created in [T3 Code](https://t3.codes).

## Building

One command builds, checks and tests a fresh clone on Windows and Linux. It needs only the .NET SDK pinned in `global.json` (11.0.100 or a later feature band).

```
build.cmd ci        # Windows
./build.sh ci       # Linux
```

Lanes (`eng/Build`, the managed build program that both shims run):

- `check`: repo checks only, no compile. The dependency allow-list (`eng/dependencies.json`, deny by default), dependency cycles, per-project READMEs and the "no iOS or Android" guard, reported as `DNGE0001` to `DNGE0007`.
- `build` (default): `check`, then build `DotNetGE.slnx` with the analyzers. Warnings are errors.
- `test` and `ci`: `build`, then every test project. `ci` is the lane the Merge Gate runs on x64 Windows, x64 Linux and arm64 Linux (`.github/workflows/merge-gate.yml`).

The banned-API list (ADRs 0027 and 0033) is enforced as `RS0030` on every project under `src/` and, through `DotNetGE.Sdk`, on every Game Module. See `src/Sdk/build/DotNetGE.Sdk.targets` for the reasoned-exemption properties.
