# Build and test

[ADR 0020](../adr/0020-testing-is-oracle-first-with-native-oracles-confined-to-ci-and-dev.md) (oracle-first testing), [ADR 0027](../adr/0027-ci-gates-merges-on-hosted-runners-and-reserves-hardware-and-wall-clock-for-nightly-and-release.md) (what CI gates and what it reserves), [ADR 0029](../adr/0029-one-repo-one-solution-with-explicit-package-boundaries-and-an-allow-listed-dependency-graph.md) (repo layout and the allow-list) and [ADR 0030](../adr/0030-all-packages-version-in-lockstep-with-stable-and-unstable-api-tiers.md) (versioning) govern this page. The build is one program, `eng/Build`, run through `build.cmd` (Windows) or `build.sh` (Linux and macOS shells).

```text
.\build.cmd ci
./build.sh test
```

`build --help` prints the lanes. The table below is derived from that text (`eng/Build/BuildProgram.cs`), and the program is the authority if they differ.

## Lanes

Every lane runs the repo checks first (the `check` lane), so a dependency or README error fails fast.

| Lane | What it does |
| --- | --- |
| `check` | Repo checks only: the Dependency Allow-list, cycles, project READMEs, no iOS or Android, the `AssemblyLoadContext` rule. |
| `build` (default) | `check`, then restore and build `DotNetGE.slnx` with analyzers and warnings as errors. |
| `test` | `build`, then every test project. |
| `cases` | `build`, then every Case suite listed in `eng/case-counts.json` on CoreCLR, as a NativeAOT executable and on Mono WASM under Node (`--hosts coreclr,aot,wasm` picks a subset). It checks the expected Case count and writes NDJSON, TRX and JUnit reports to `artifacts/cases`. |
| `fragments` | The Change Fragment gate: fails when the public-API files differ from the merge base (`--base`) and no matching Change Fragment was added. |
| `release` | Packs every package at one lockstep Engine Version, verifies them and generates release notes from the Change Fragments. Without `--publish` it is a dry run into `artifacts/release/feed`. |
| `release-gates` | Fails unless every workflow named in `eng/release-gates.json` has a successful run on `--sha`. |
| `sample` | Builds `samples/PlatformLayer.Stub`, an out-of-tree Platform Layer, from the packed packages only, runs the Platform Layer Conformance Suite on it, and checks that the suite fails each deliberate defect. Needs the feed a release dry run fills. |
| `crate-dash` | NativeAOT-publishes the sample's desktop Launcher and Server for this OS and runs them, Mono-AOT-publishes the browser Launcher and runs it in headless Chromium within `eng/browser-budget.json`, and archives every build. |
| `stress-3d` | The same for the 3D stress demo (`samples/Stress3D`): NativeAOT-publishes the desktop Launcher for this OS and runs it on the dummy driver, Mono-AOT-publishes the browser Launcher and runs it in headless Chromium in both Game placements, and archives every build. |
| `stress-2d` | NativeAOT-publishes the 2D stress demo's desktop Launcher for this OS and runs it for a fixed number of Frames, Mono-AOT-publishes its browser Launcher and runs it in headless Chromium within `eng/browser-budget.json`, and archives every build. It proves the demo boots, runs and ships; its frame time is measured by the Launcher's own `--report` mode on a real adapter and recorded in [performance](performance.md). |
| `browser` | Publishes the browser test Launchers with Mono AOT, runs them in headless Chromium in both Game placements, and checks bundle size and linear memory against `eng/browser-budget.json`. |
| `hardware` | The Hardware Lane: runs the suites marked `hardware` in `eng/case-counts.json` on a real GPU and fails if a host used a software adapter. |
| `nightly` | Fresh random seeds on every Case suite on CoreCLR, then the Oracle drift check. Never a merge gate. |
| `benchmarks` | Wall-clock benchmarks in Release; with `--history` it compares each scene with the median of stored history and fails on a regression (time for every scene, allocated bytes for the text layout scenes, which need `oracles fetch font-lato-regular` first). |
| `frame-bench` | The frame-time harness in Release on the real GPU: median, p95, p99, max, allocation and collections of five fixed scenes at three counts, with the hardware identity, in `artifacts/frame-bench`. Fails when a warm frame allocates over its budget in `eng/frame-bench.json`; with the stored baseline (and `--history`) it alerts on a median over the threshold. `--record` renews `eng/frame-baseline.json`. See [Performance](performance.md). |
| `ci` | The Merge Gate lane: the tolerance gate (`oracles check-tolerances` against the base), fetch the pinned Oracles, test, cases, the browser lane, the sample game (`crate-dash`), the 3D stress demo (`stress-3d`), the 2D stress demo (`stress-2d`), a dry-run release, then the Platform Layer sample. |

Other commands: `build convert-cases <ndjson>` turns a Case run's NDJSON into TRX or JUnit, and `build oracles fetch|record|drift|check-tolerances` manages Oracles. `--case <name>` reruns one Case, and `--seed <n>` forces a random Case's seed (a failing random Case prints the one-line rerun).

`global.json` pins the .NET SDK (11.0.100) and the test runner is Microsoft.Testing.Platform.

## What the repo checks enforce

All of these are enforced by `eng/Build` (`RepoChecks.cs` and its neighbours). The ones that matter most day to day:

| Ids | Rule |
| --- | --- |
| DNGE0001 to DNGE0004 | Every project is in the allow-list, references only what it lists (projects and packages), and the graph has no cycles. |
| DNGE0005, DNGE0006 | Every project has a README with an `Allowed references:` line that matches the allow-list. |
| DNGE0007, DNGE0008 | No iOS or Android; `AssemblyLoadContext` only in the dev launcher. |
| DNGE0020 to DNGE0026 | Oracle manifest and Recorded Oracle Output hashes, Recording hygiene, a size budget, Git LFS rules, tolerance changes, a 256 KiB limit on the game Recording corpus, and a tolerance gate that finds no base to compare with (the build fails in CI rather than skip). |
| DNGE0101 | A banned-API exemption needs a recorded reason. |
| DNGE0201 to DNGE0204 | The Change Fragment gate. |
| DNGE0301 to DNGE0303 | The public-API tier analyzer. |
| DNGE0407 | The release gates. |
| DNGE0410, DNGE0411 | The browser size and memory budget. |
| DNGE0420 to DNGE0423 | The Hardware Lane, nightly and benchmarks lanes. |
| DNGE0424, DNGE0425 | The frame-bench lane: a failure (allocation over budget, a missing result, a software adapter) and a frame-time regression alert. |
| DNGE0430 to DNGE0435 | The Crate Dash lane. |
| DNGE0440 to DNGE0444 | The 3D stress demo lane. |
| DNGE0445 to DNGE0449 | The 2D stress demo lane. |

## Cases, Oracles, goldens and Conformance Suites

[ADR 0020](../adr/0020-testing-is-oracle-first-with-native-oracles-confined-to-ci-and-dev.md) puts every correctness check on an **Oracle**: a native tool, a specification corpus, a naive reference, or another configuration of our own code.

**Cases.** A **Case** is one test: a name, capability tags and a body, a `static void` method marked `[Case]` and registered by a source generator into `<AssemblyName>.GeneratedCases.All`, so any host can run it without reflection. `Testing.Cases` provides the `Assert` API, the runner and an NDJSON report. The same Case suite is built three ways: a CoreCLR host, a NativeAOT executable and a Mono WASM host run under Node. That is what `cases` runs, and it is the reason core packages must run on all three. `eng/case-counts.json` records the expected count for each suite, so a Case that silently stops registering fails the lane. Some suites are also wrapped as MSTest projects for the IDE.

**Oracles.** `eng/oracles/manifest.json` lists the pinned native Oracles and large corpora (headless Chromium, tint, naga, FreeType, ffmpeg and others) with versions, https sources and SHA-256 hashes per platform. `build oracles fetch` downloads and verifies them into the git-ignored `eng/oracles/.cache`. A Case that needs one calls `OracleCache.Require`, and a missing Oracle skips loudly on a developer machine and fails when `CI=true`. Native Oracles never ship and are never required to build the engine. Box2D and Jolt outputs are recorded under `tests/recordings`, but they are not wired into the manifest.

**Recorded Oracle Outputs.** The stored output of running an Oracle over a fixed corpus (`eng/oracles/recordings.json`, files under `tests/recordings/<oracle>`). They are never hand-edited: `oracles record` writes them with the hashes of the input, output and Oracle version, and the repo check fails if any stops matching. The nightly `oracles drift` reruns each live Oracle and fails if one drifted. For example the shaper is compared with `hb-shape`, the rasteriser with FreeType, physics with Box2D and Jolt recordings, and the Shader Compiler with Tint and `spirv-val`.

**Goldens.** A **golden** is a stored expected image. `tests/DotNetGE.Images.Cases` draws scenes through the real Renderers on the Vulkan Backend (and the triangles on D3D12), reads the pixels back and compares them to a golden within a named per-scene tolerance (`tolerances.json`), after hand-worked probes that do not depend on the golden. Goldens are recorded on the lavapipe software adapter, which is the adapter the Merge Gate has. Loosening a tolerance needs a `loosened` entry with a reason (`oracles check-tolerances`). The Crate Dash scene is among them: the sample is played for 258 Frames by a bot and drawn offline.

**Conformance Suites.** A **Conformance Suite** is a set of Cases that every implementation of one public interface must pass, shipped as a package so out-of-tree implementers can run it: `DotNetGE.Conformance.Rhi` (a Backend), `DotNetGE.Conformance.Platform` (a Platform Layer) and `DotNetGE.Conformance.Net` (a Transport). `DotNetGE.Conformance.Audio` exists but is a skeleton. Hosts under `tests/` run each suite against each implementation, for example `tests/DotNetGE.Net.Udp.Conformance.Host` and `tests/DotNetGE.Rhi.Vulkan.Host`.

## Recordings and the Equivalence Harness

A **Recording** (`.dnrec`, header `DNRC`) captures a session: its start state, every Frame Request and Input Batch, optionally the Platform Commands the Game returned, and World-hash checkpoints. `RecordingReplayer.Replay` replays one on the headless layer and stops at the first mismatch, naming the Frame and the kind. The corpus is under `tests/recordings/game` (made by `DotNetGE.Recordings.Tests`) and `tests/recordings/crate-dash`, and `DotNetGE.Recordings.Cases` replays all of it, including a legacy-version Recording so old files keep loading. The Crate Dash Recording is committed and replayed by the sample's Case suite; DNGE0025 caps the game corpus at 256 KiB.

The **Equivalence Harness** (`tests/DotNetGE.Core.Cases/EquivalenceHarness.cs`) runs one scenario, a start World and a Schedule and the Phases to run each Fixed Update, under the serial executor and under candidates, then compares the resulting Worlds byte for byte, chunk by chunk. It is used for the parallel executor, for Change Version re-runs, and for a run interrupted by a Snapshot restore. This is how the rule "parallel must equal serial" is held, not by convention.

## Workflows

All four are GitHub Actions and call the same build program.

| Workflow | When | What |
| --- | --- | --- |
| `merge-gate.yml` | Every pull request and push | The `ci` lane on hosted Windows, Ubuntu and Ubuntu ARM runners. Deterministic, fixed seeds derived from the commit, no GPU hardware. |
| `hardware-lane.yml` | Nightly and by hand | `build hardware` on a self-hosted Windows GPU runner. It never gates a merge, and opens a tracked failure when it fails. |
| `nightly.yml` | Nightly and by hand | `build nightly` (random seeds, Oracle drift) on Ubuntu and Windows, and `build benchmarks` and `build frame-bench` on the GPU runner. Opens a tracked failure when it fails. |
| `release.yml` | A pushed `v*` tag | Checks the release gates, builds a release candidate on Windows, Ubuntu and Ubuntu ARM, runs `build release --tag`, and publishes from a protected `release` environment with `--publish`. |

The **Merge Gate** is the deterministic subset: it runs only on hosted runners and needs no GPU. The **Hardware Lane** holds what needs a real GPU (the Vulkan result tests, the image tests, the Shader Compiler's D3D12 differential); a release requires it green but a merge does not.

## Versioning and the release pipeline

All packages version in lockstep at the Engine Version in `Directory.Build.props`, currently `0.1.0`, which is the version of the next release: nothing has shipped, so no `PublicAPI.Shipped.txt` exists yet. The API of each package is recorded in its `PublicAPI.Unshipped.txt`, every API is Stable or Unstable (all SPIs, the Command Stream and the browser message layouts are Unstable), and a change to those files needs a **Change Fragment**, a file in `changes/`, that the `fragments` lane matches against the diff. Release notes are generated from the fragments. The `release` lane packs and verifies the packages at one version, and `sample` proves an out-of-tree Platform Layer builds from the packed feed alone.

What the release pipeline has not done: only the dry run has been exercised. No tag has been pushed, no green Hardware Lane has been recorded for a candidate, no GitHub prerelease has been created, and NuGet trusted publishing has not been exercised. Crate Dash's own dry-run notes (`samples/CrateDash`) list the same gaps, and also that no Linux build has been run and no real speakers have been listened to.

## Running locally

- `.\build.cmd` builds. `.\build.cmd test` runs the test projects. `.\build.cmd cases --hosts coreclr` is the quick loop for a Case suite.
- The `wasm-tools` workload and the pinned Chromium (`build oracles fetch`) are needed for the browser lanes. A developer machine skips them loudly, and CI fails if they are missing.
- Environment: `DOTNETGE_REQUIRE_VULKAN=1` and `DOTNETGE_REQUIRE_D3D12=1` turn "skip when there is no adapter" into a failure, which CI sets. `DOTNETGE_REQUIRE_ORACLES=1` (which the `ci` lane sets after it has fetched the Oracles) turns a test's "the fetched Oracle is not there" skip into a failure. `DOTNETGE_REAL_WINDOW=1` opens a real window in the desktop layer's tests.
- A Windows run of the Vulkan tests used to crash the test process with `0xC0000005` when other builds and GPU work ran beside it: the NVIDIA driver faulted when a process destroyed its last `VkInstance` and made the next. The Vulkan Backend now keeps one bare instance alive for the life of the process (ADR 0046), and `BackendChurnTests` holds it. A crash like this again is a real failure to diagnose, not a flake to re-run.
