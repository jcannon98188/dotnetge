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

- `check`: repo checks only, no compile. The dependency allow-list (`eng/dependencies.json`, deny by default), dependency cycles, per-project READMEs and the "no iOS or Android" guard, reported as `DNGE0001` to `DNGE0007` and `DNGE0020` to `DNGE0024` (Oracle manifest, recordings, size budget, Git LFS, tolerances).
- `build` (default): `check`, then build `DotNetGE.slnx` with the analyzers. Warnings are errors.
- `test`: `build`, then every test project.
- `cases`: `build`, then every Case suite in `eng/case-counts.json` on CoreCLR, as a NativeAOT executable and on Mono WASM under Node (`--hosts coreclr,aot,wasm` picks a subset). Each host is told the expected Case count, so a silently missed Case fails the run. NDJSON, TRX and JUnit reports land in `artifacts/cases`.
- `ci`: fetch the pinned Oracles, then `test`, then `cases`. This is the lane the Merge Gate runs on x64 Windows, x64 Linux and arm64 Linux (`.github/workflows/merge-gate.yml`).

`build oracles fetch|record|drift|check-tolerances` is the Oracle tooling of ADR 0020 (manifest, fetch script, Recorded Oracle Outputs, drift check, tolerances); see `eng/oracles/README.md`. `build cases --case <name> --seed <n>` reruns one Case with a fixed seed, which is the one-line command a failed random Case prints.

`build convert-cases <ndjson> [--trx <file>] [--junit <file>]` converts a Case run's NDJSON to TRX and JUnit XML.

The banned-API list (ADRs 0027 and 0033) is enforced as `RS0030` on every project under `src/` and, through `DotNetGE.Sdk`, on every Game Module. See `src/Sdk/build/DotNetGE.Sdk.targets` for the reasoned-exemption properties.
