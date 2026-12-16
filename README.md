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

- `check`: repo checks only, no compile. The dependency allow-list (`eng/dependencies.json`, deny by default), dependency cycles, per-project READMEs and the "no iOS or Android" guard, reported as `DNGE0001` to `DNGE0007` and `DNGE0020` to `DNGE0025` (Oracle manifest, recordings, size budget, Git LFS, tolerances, the game Recording corpus budget).
- `build` (default): `check`, then build `DotNetGE.slnx` with the analyzers. Warnings are errors.
- `test`: `build`, then every test project.
- `cases`: `build`, then every Case suite in `eng/case-counts.json` on CoreCLR, as a NativeAOT executable and on Mono WASM under Node (`--hosts coreclr,aot,wasm` picks a subset). Each host is told the expected Case count, so a silently missed Case fails the run. NDJSON, TRX and JUnit reports land in `artifacts/cases`.
- `hardware`: the Hardware Lane (ADR 0027) for the one self-hosted Windows GPU runner: fetch the Oracles, build, then run the Case suites `eng/case-counts.json` marks `"hardware": true` (the Vulkan Backend's result tests, the image tests, the Shader Compiler's differential D3D12 execution) on the real GPU. The hosts are told to use a hardware adapter (`DOTNETGE_VULKAN_ADAPTER`, `DOTNETGE_IMAGE_ADAPTER`, `DOTNETGE_D3D12_ADAPTER`), and the lane fails (`DNGE0420`) when a Vulkan host reports a software adapter or none. Reports and a `summary.json` naming the commit and the adapters land in `artifacts/hardware`. `.github/workflows/hardware-lane.yml` runs it nightly and on a manual dispatch for a release candidate; the release gate waits for that run, by name, on the exact release commit.
- `nightly`: every Case suite on CoreCLR with fresh random seeds (`DOTNETGE_SEED_SALT`, printed first so a night can be replayed), then the Oracle drift check; it fails on a failing Case or a drifted Recorded Oracle Output, and refuses a forced `DOTNETGE_SEED` (`DNGE0421`). Never a merge gate (`.github/workflows/nightly.yml`, which opens a tracked failure when it fails).
- `benchmarks [--history <directory>]`: the wall-clock benchmarks (`tests/DotNetGE.Benchmarks`: ECS iteration, mixer, 2D physics step, GUI layout) in Release. With `--history` it compares each scene with the median of its last runs in `<directory>/history.ndjson`, appends this run, and fails (`DNGE0422`) when a scene is more than the percentage in `eng/benchmarks.json` over that median; a missing scene is `DNGE0423`. The nightly workflow keeps the history on the orphan `benchmarks` branch.
- `fragments --base <ref>`: the Change Fragment gate. A change to a package's public-API files (`PublicAPI.Shipped.txt`, `PublicAPI.Unshipped.txt`, maintained against the API analyzer in `eng/Api.Analyzers`) fails without a matching, version-appropriate fragment in `changes/` (see `changes/README.md`). Every lane runs it when `--base` or `DOTNETGE_BASE_REF` is given; the Merge Gate passes the pull request's base.
- `release`: packs every project under `src/` in Release at the one lockstep Engine Version (`<EngineVersion>` in `Directory.Build.props`), verifies the packages (one package per project, all at that version, engine dependencies pinned to it, a symbol package beside each), writes `artifacts/release/RELEASE_NOTES.md` from the Change Fragments and pushes to the local feed `artifacts/release/feed`. This is a dry run. `--publish` pushes to nuget.org instead and only works from a tag build in GitHub Actions with the short-lived key of NuGet trusted publishing (`.github/workflows/release.yml`, no long-lived secret). `release-gates` is a lane of its own (below).
- `release-gates --runs <json> --sha <commit>`: checks that the Merge Gate and the Hardware Lane (`eng/release-gates.json`) are green on the release commit.
- `sample`: builds `samples/PlatformLayer.Stub`, an out-of-tree Platform Layer, from the packed packages in the release feed only (its own build props and `nuget.config`, a restore from scratch into its own packages folder), then runs the Platform Layer Conformance Suite on it and the check that the suite fails each of the stub's deliberate defects. Needs the feed a `release` dry run fills.
- `browser`: publishes the browser Launchers (`tests/DotNetGE.Launcher.Browser.Smoke` and `.Canvas`) with Mono AOT and runs them in headless Chromium in both Game placements. It checks the bundle size and the linear-memory high-water mark of both placements against `eng/browser-budget.json`, that each run executed exactly the Cases `eng/case-counts.json` declares in `browserSuites`, the canvas golden, resize, tone and surface loss, and that an over-budget build fails. A missing `wasm-tools` workload or Chromium is a loud skip on a developer machine (the lane says it did not pass) and a failure in CI (`DNGE0414`).
- `crate-dash`: the sample game, Crate Dash (`samples/CrateDash`, ADR 0029): NativeAOT-publishes its desktop Launcher and dedicated Server for the host's OS and runs them (the Launcher for a fixed number of Frames on SDL's dummy video driver, the Server's self-test over UDP and over WebSocket), Mono-AOT-publishes its browser Launcher and runs it in headless Chromium in both Game placements within `eng/browser-budget.json`, and archives every build under `artifacts/crate-dash/archives` (`--out` picks another directory). A missing `wasm-tools` workload or Chromium is a loud skip on a developer machine and a failure in CI (`DNGE0430` to `DNGE0435`). A `vX.Y.Z-rc.N` tag runs it on every host in `.github/workflows/release.yml` and attaches the archives to the GitHub prerelease of the release candidate, once the Merge Gate and the Hardware Lane are green on that commit.
- `ci`: the tolerance gate (`oracles check-tolerances` against the pull request base, or `origin/main`; `DNGE0026` when there is none), fetch the pinned Oracles, then `test`, then `cases`, then `browser`, then `crate-dash`, then a dry-run `release`, then `sample`, so packing every package at one version and building an out-of-tree layer from those packages are checked on every Merge Gate run. This is the lane the Merge Gate runs on x64 Windows, x64 Linux and arm64 Linux (`.github/workflows/merge-gate.yml`).

`build oracles fetch|record|drift|check-tolerances` is the Oracle tooling of ADR 0020 (manifest, fetch script, Recorded Oracle Outputs, drift check, tolerances); see `eng/oracles/README.md`. `build cases --case <name> --seed <n>` reruns one Case with a fixed seed, which is the one-line command a failed random Case prints.

`build convert-cases <ndjson> [--trx <file>] [--junit <file>]` converts a Case run's NDJSON to TRX and JUnit XML.

The banned-API list (ADRs 0027 and 0033) is enforced as `RS0030` on every project under `src/` and, through `DotNetGE.Sdk`, on every Game Module. See `src/Sdk/build/DotNetGE.Sdk.targets` for the reasoned-exemption properties.
