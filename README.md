<img src="assets/icon.svg" width="64" height="64" alt="">

# DotNetGE

A code-centric, ECS-style game engine for .NET, aimed at 2D and 3D games that run on desktop and in the browser. Games are written in C# as plain-data Components and Systems; the engine is a set of small packages with an explicit dependency graph, written in managed code from the shader compiler to the physics.

DotNetGE is pre-release. The Engine Version in `Directory.Build.props` is `0.1.0`, which is the version of the next release: nothing has been published to NuGet and no release tag exists yet. Read [Status and known gaps](#status-and-known-gaps) before you plan around anything.

## Goals

- **Code first.** Gameplay lives in Systems, which are static C# methods the build turns into scheduled, reflection-free descriptors ([ADR 0001](docs/adr/0001-tick-driven-systems-first-game-host.md), [ADR 0003](docs/adr/0003-generated-systems-with-declared-access-and-serial-equivalent-execution.md)). There is no editor.
- **Deterministic.** A Frame is a sequence of Fixed Updates and one Variable Update. The scheduler runs Systems as if serially, a World can be captured as a Snapshot, and a Recording replays a session and checks World hashes ([ADR 0003](docs/adr/0003-generated-systems-with-declared-access-and-serial-equivalent-execution.md), [ADR 0013](docs/adr/0013-change-versions-and-re-runnable-system-sets.md), [ADR 0020](docs/adr/0020-testing-is-oracle-first-with-native-oracles-confined-to-ci-and-dev.md)).
- **One game, many Platform Layers.** The Game never sees an operating system. A Platform Layer (SDL3 on desktop, a Shim and Worker Host in the browser, a headless one for tests) hands it a Frame Request and an Input Batch and applies the Platform Commands it records ([ADR 0016](docs/adr/0016-platform-layer-is-data-in-per-frame-and-recorded-commands-out.md)).
- **Our own managed stack.** Shader Compiler, text shaping and glyph atlases, GUI layout, 2D and 3D physics, audio mixing, the RHI Backends and the network protocol are written in C# in this repository ([ADR 0007](docs/adr/0007-sdl3-on-desktop-own-browser-layer-and-own-generated-bindings.md), [ADR 0009](docs/adr/0009-shaders-are-wgsl-compiled-by-our-own-managed-compiler.md), [ADR 0015](docs/adr/0015-text-is-our-own-managed-stack-with-full-script-shaping-and-on-demand-glyph-atlases.md), [ADR 0019](docs/adr/0019-physics-is-our-own-managed-engine-over-ecs-components-in-two-optional-packages.md)).
- **AOT friendly.** Engine code avoids reflection ([ADR 0027](docs/adr/0027-ci-gates-merges-on-hosted-runners-and-reserves-hardware-and-wall-clock-for-nightly-and-release.md)). Every Case suite runs on CoreCLR, as a NativeAOT executable and on Mono WASM under Node.
- **Oracle-first testing.** Every subsystem is checked against an Oracle (a native tool, a specification corpus, a naive model, or another configuration of our own code), and native Oracles run in CI only ([ADR 0020](docs/adr/0020-testing-is-oracle-first-with-native-oracles-confined-to-ci-and-dev.md)).

## What is built

This is what the code does today. The per-package READMEs under `src/` and `tools/` carry the detail.

| Area | State |
| --- | --- |
| ECS (`DotNetGE.Core`) | Archetype chunks of unmanaged Components, 64-bit generational Entities, Command Buffers, generated Systems with declared access, a deterministic scheduler with serial and parallel executors, Change Versions, Prediction Sets, Snapshots, Scenes, Recordings. |
| Services in Core | Time, Platform, Assets and Content Packs, Input (Actions, Bindings, Local Players, Gestures), the Transform family. |
| Rendering | An RHI shaped like WebGPU, with Vulkan, Direct3D 12, WebGPU and null Backends; a managed WGSL Shader Compiler with SPIR-V and DXIL output; a Graphics Service; a 2D Renderer, a 3D Renderer and a GUI Renderer; GPU Particles. |
| Optional packages | Physics 2D (a Box2D v3.1.1 port) and Physics 3D (Jolt-parity solver), Animation (sprite clips, skeletons, IK), Audio (Voices, Buses, WAV, FLAC and Vorbis), Net (server-authoritative replication, Prediction, lag compensation), a retained GUI with flexbox layout, an immediate-mode Debug UI, Text (Latin, Hebrew, Arabic, Syriac, Thai and Lao shaping). |
| Platform Layers | Desktop (SDL3), browser (Mono AOT, WebGPU, WebAudio), headless. |
| Tooling | A content baker, a dev launcher with Reload, the `eng/Build` program with every CI lane, repo checks. |
| Sample | Crate Dash, a 2D platformer with a dedicated Server, drawn live on Vulkan, Direct3D 12 and in the browser. The 2D stress demo (`samples/Stress2D`) pushes the 2D renderer to its limit and reports its frame time against a stated target, and the 3D stress demo (`samples/Stress3D`) does the same for a crowd of lit, shadowed, instanced meshes. |

## Platforms and Backends

| Target | Backend | Status |
| --- | --- | --- |
| Windows x64, desktop | Vulkan 1.3 | The default. Crate Dash is presented live and was run by hand on an NVIDIA RTX 2060 SUPER. Verified. |
| Windows x64, desktop | Direct3D 12 | Built and presented live, opt-in with `--backend d3d12`. Not the default: `D3D12Policy.IsWindowsDefaultBackend` is `false` until the DXIL gates of [ADR 0009](docs/adr/0009-shaders-are-wgsl-compiled-by-our-own-managed-compiler.md) pass in CI. The Merge Gate runs it on WARP. |
| Linux x64, desktop | Vulkan 1.3 | The packages build and the Case suites pass in the Merge Gate against Mesa lavapipe, and SDL3 is compiled from pinned source. The Linux Launcher has never been published or opened in a real window. Unverified. |
| Linux arm64, desktop | Vulkan 1.3 | Build and Cases only, in the Merge Gate. There is no `linux-arm64` SDL3 pack, so no Launcher runs. Unverified. |
| Browser | WebGPU | Mono AOT, single-threaded, the Game in a Web Worker or on the main thread. Verified only in headless `chrome-headless-shell` over SwiftShader. No run on a hardware GPU and no other browser. |
| macOS | Metal | Designed for ([ADR 0032](docs/adr/0032-macos-and-metal-are-designed-for-as-an-apple-silicon-backend-with-text-msl-and-an-evidence-only-mac-lane.md)), no code. |
| iOS, Android, consoles | none | Designed for ([ADR 0033](docs/adr/0033-mobile-and-console-are-designed-for-through-an-append-only-lifecycle-and-surface-contract-with-no-mobile-code-in-v1.md)), no code. A check (`DNGE0007`) keeps iOS and Android identifiers out of the build. |

## Quick start

You need the .NET SDK pinned in `global.json` (11.0.100 or a later feature band) and Git. The WebAssembly Cases need Node.js, and the browser lanes need the `wasm-tools` workload and the pinned Chromium (`build oracles fetch`); without them those lanes skip loudly on a developer machine and fail in CI. On Linux the build compiles SDL3 and needs `cmake`, `build-essential` and `pkg-config`.

```
# Windows                          # Linux
.\build.cmd                        ./build.sh                 # repo checks, then build DotNetGE.slnx
.\build.cmd test                   ./build.sh test            # build, then every test project
.\build.cmd cases                  ./build.sh cases           # every Case suite on CoreCLR, NativeAOT and Mono WASM
.\build.cmd ci                     ./build.sh ci              # what the Merge Gate runs
```

Run the sample game (Windows; the Linux Launcher is the same file built for Linux and is unverified):

```
dotnet run --project samples/CrateDash/CrateDash.Launcher.Windows
dotnet run --project samples/CrateDash/CrateDash.Launcher.Windows -- --backend d3d12
dotnet run --project samples/CrateDash/CrateDash.Server -- --self-test
.\build.cmd crate-dash                  # publish and run everything, archive it
```

Arrow keys or A and D run, Space jumps, Enter restarts. The [Writing a game](docs/engine/writing-a-game.md) page walks through the code.

Run the 3D stress demo, a crowd of thousands of lit, shadowed, instanced meshes that steps up in scale with a counter showing when the frame budget breaks ([ADR 0044](docs/adr/0044-the-3d-stress-demo-judges-itself-against-a-60-hz-budget-by-the-mean-frame-interval-and-steps-up-a-twelve-level-ladder.md)):

```
dotnet run --project samples/Stress3D/Stress3D.Launcher.Windows -c Release
dotnet run --project samples/Stress3D/Stress3D.Launcher.Windows -c Release -- --backend d3d12 --bench
.\build.cmd stress-3d                   # publish and run everything, archive it
```

Up and Down step the scale. `--bench` runs the ladder and prints a table, and the ADR records what it measured and on what machine.

Run the 2D stress demo, tens of thousands of animated sprites, Particles and physics bodies that climbs a ladder of loads and reports its frame time against a stated target ([ADR 0045](docs/adr/0045-the-2d-stress-demo-climbs-a-ladder-of-loads-against-a-stated-target-and-draws-its-counter-with-a-sprite-renderer-of-its-own.md)):

```
dotnet run --project samples/Stress2D/Stress2D.Launcher.Windows -c Release -- --report   # measured offscreen against its target
dotnet run --project samples/Stress2D/Stress2D.Launcher.Windows -c Release -- --backend d3d12
.\build.cmd stress-2d                    # publish and run everything, archive it
```

## Build lanes

`build.cmd` and `build.sh` both run `dotnet run --project eng/Build`. Every CI workflow is a thin wrapper over one lane, so any lane reproduces locally with the same command. This list follows the usage text of `eng/Build/BuildProgram.cs`; run `.\build.cmd --help` for the current one.

- `check`: repo checks only. The dependency allow-list, cycles, project READMEs and the no iOS or Android guard (`DNGE0001` to `DNGE0008`), and the Oracle and size-budget checks.
- `build` (the default): `check`, then restore and build `DotNetGE.slnx` with analyzers. Warnings are errors.
- `test`: `build`, then every test project.
- `cases`: `build`, then every Case suite in `eng/case-counts.json` on CoreCLR, as a NativeAOT executable and on Mono WASM under Node (`--hosts` picks a subset), checking the expected Case count.
- `fragments --base <ref>`: the Change Fragment gate.
- `release`: pack every package at one lockstep Engine Version and verify them. Without `--publish` it is a dry run into `artifacts/release/feed`.
- `release-gates`: fail unless every workflow in `eng/release-gates.json` has a successful run on `--sha`.
- `sample`: build `samples/PlatformLayer.Stub`, an out-of-tree Platform Layer, from the packed packages only and run the Platform Layer Conformance Suite on it.
- `crate-dash`: publish and run Crate Dash (desktop Launcher and Server with NativeAOT, browser Launcher with Mono AOT in headless Chromium) and archive every build.
- `stress-3d`: publish and run the 3D stress demo (desktop Launcher with NativeAOT, browser Launcher with Mono AOT in headless Chromium) and archive every build.
- `stress-2d`: publish and run the 2D stress demo (desktop Launcher with NativeAOT, browser Launcher with Mono AOT in headless Chromium) and archive every build.
- `browser`: publish the browser test Launchers with Mono AOT, run them in headless Chromium and check the bundle size and linear memory against `eng/browser-budget.json`.
- `hardware`: the Hardware Lane, for the self-hosted GPU runner.
- `nightly`: fresh-seed Cases on every suite, then the Oracle drift check. Never a merge gate.
- `benchmarks`: the wall-clock benchmarks in Release, compared with stored history when `--history` is given.
- `frame-bench`: the frame-time harness on the real GPU (frame time, allocation and collections of five fixed scenes at three counts, with the hardware identity), judged against `eng/frame-bench.json` and compared with the stored baseline; the nightly run adds `--history`.
- `ci`: the Merge Gate lane: the tolerance gate (`oracles check-tolerances`), fetch the pinned Oracles, `test`, `cases`, `browser`, `crate-dash`, `stress-3d`, `stress-2d`, a dry-run `release`, then the `sample`.

`build oracles fetch|record|drift|check-tolerances` is the Oracle tooling (see `eng/oracles/README.md`). [Build and test](docs/engine/build-and-test.md) explains how the lanes, Cases, goldens and the release pipeline fit together.

## Repository layout

```
src/        runtime packages, one assembly each, packed at one lockstep Engine Version
tools/      build-time and development tools (baker, Shader Compiler, dev launcher, binding generator)
samples/    Crate Dash (the sample game and release candidate), the 2D and 3D stress demos and PlatformLayer.Stub
tests/      Case suites, their CoreCLR, NativeAOT and Mono WASM hosts, MSTest projects, goldens, Recordings
eng/        the build program (eng/Build), the dependency allow-list, Oracle manifest, budgets, API analyzers
docs/       adr/ (46 architecture decision records), engine/ (this documentation), agents/ (workflow notes)
changes/    Change Fragments
assets/     the repository icon
GLOSSARY.md the project's language
```

One repository, one solution (`DotNetGE.slnx`), one assembly per package, and a checked-in Dependency Allow-list that denies every project reference it does not list ([ADR 0029](docs/adr/0029-one-repo-one-solution-with-explicit-package-boundaries-and-an-allow-listed-dependency-graph.md)). `Directory.Build.props` sets `net11.0`, nullable and warnings as errors.

## Documentation

- [docs/engine/](docs/engine/README.md): the engine documentation, starting with the index.
  - [Architecture](docs/engine/architecture.md): layers, packages, dependency rules and the Frame loop.
  - [The ECS](docs/engine/ecs.md): World, Components, Systems, Queries, scheduling, Snapshots, determinism.
  - [Core services](docs/engine/services.md): Assets, Input, Audio, Text, Net, Physics, Animation, GUI, Particles.
  - [Rendering](docs/engine/rendering.md): the RHI, Backends, Shader Compiler, Graphics Service, Renderers, presentation.
  - [Platform layers](docs/engine/platform-layers.md): desktop, browser, headless and the Launcher.
  - [Build and test](docs/engine/build-and-test.md): lanes, Cases, Oracles, goldens, Recordings, the Merge Gate and the release pipeline.
  - [Performance baseline](docs/engine/performance.md): the frame-time harness, the first stored baseline, its noise and what is not measured.
  - [Writing a game](docs/engine/writing-a-game.md): a walkthrough of Crate Dash.
  - [Glossary pointers](docs/engine/glossary-pointers.md)
- [GLOSSARY.md](GLOSSARY.md): the project's language. The docs use its terms exactly.
- [docs/adr/](docs/adr): the architecture decisions, numbered 0001 to 0033.

## Status and known gaps

The engine is a complete first build with a playable sample, not a released product. The ticket Answers in `.tasklog/engine-v1-build/` record each gap below. This list is deliberately plain.

**Release and project**

- Nothing is released. The release pipeline has only been dry-run: a real `vX.Y.Z-rc.N` tag meeting a green Hardware Lane, the GitHub prerelease step and NuGet trusted publishing have not been exercised, and the NuGet.org policy cannot be checked from the repository.
- There is no `LICENSE` file yet. Until one is added, no licence is granted for this code. A few files carry their own licences (for example the Yoga fixtures in `tests/recordings/gui-layout/YOGA-LICENSE` and the OFL fonts of the text Cases).
- No API has shipped: there are no `PublicAPI.Shipped.txt` files, so the Stable API tier of [ADR 0030](docs/adr/0030-all-packages-version-in-lockstep-with-stable-and-unstable-api-tiers.md) has no baseline yet, and several packages state their API as Unstable.

**Platforms**

- Only Windows x64 has been run by hand on real hardware. The Hardware Lane exists and runs on one self-hosted Windows GPU runner, but a release candidate has not met it.
- Linux builds and passes Cases on hosted runners against a software Vulkan adapter. The Linux desktop Launcher, real Linux windows and real speakers are unproven, and there is no `linux-arm64` SDL3 pack.
- The browser path is verified on SwiftShader in headless Chromium only. The browser Launcher's HUD has no label because the browser has no font to hand it.
- Metal, macOS, iOS, Android and consoles have no code.

**Core**

- A `[System]` method takes Components, `Entity`, a `CommandBuffer`, the `World`, Services (`in S`, `ref S`), Resources (`in R`, `ref R`) and Events (`EventWriter<E>`, `EventReader<E>`), and the scheduler orders by what it declares. The engine's own System factories (`Gui.Systems()`, the Renderers, physics, the network endpoints) and the parts of the Crate Dash host that need host fields are still hand-written `SystemDescriptor`s that close over their Service. The physics packages still report contacts as data (`PhysicsQueries2D.ContactEvents`) rather than as Events.
- The physics packages write their own `Pose2D` and `Pose3D` rather than the Transform family, so a game bridges them to what a Renderer draws (Crate Dash keeps a `Visual` Component in step with the pose).
- Gamepad and touch events are handled by the Input Service and can be scripted on the headless layer, but the desktop layer does not yet emit them.
- Reload in the dev launcher works for a single World.

**Rendering and content**

- The MSBuild task that compiles a game's own shaders does not exist. The engine's shaders are compiled at build time into `DotNetGE.EngineShaders`; a game's shader pipeline is a later piece of work.
- ASTC and ETC2 texture encoders are deferred (`DNGEBK011`); BC is the only block format the baker writes. The Content Importers, Content Processors and Json Schema tool projects are skeletons.
- The 2D Renderer has no 9-slice drawing or Y-sorting yet; the Particles and Debug UI Renderers are not wired into the dev launcher.
- The Shader Compiler runs on CoreCLR only (it is build and dev tooling), lowers a subset of WGSL (no `f16`, subgroup operations and others, each a `WGSL7xxx` error), and its SPIR-V output relies on robust buffer access.

**Services**

- Text: Latin, Hebrew, Arabic, Syriac, Thai and Lao shaping are built. Indic, Khmer, Myanmar, Hangul and Universal Shaping Engine scripts are not. There is no Text Edit State Component or Composition type; the text edit model in `src/Text/Editing` is tested against a Chromium Oracle but is not wired into the GUI router, so the GUI has no editable text field yet.
- Audio: WAV, FLAC and Vorbis decode, and Null, Offline, Software (SDL3) and WebAudio Backends. WebAudio does not stream. `DotNetGE.Conformance.Audio` is a skeleton.
- Net: Loopback, UDP and WebSocket Transports, replication, Prediction and lag compensation. There is no interpolation of other Clients' Entities, no compression and no TLS for a listening WebSocket Transport. `DotNetGE.Net.Browser` is empty by design: the browser uses the WebSocket Transport from `DotNetGE.Net`.
- Physics 3D has no joint springs, position-mode motors or twist limits, and continuous collision does not cover dynamic against dynamic.

## Contributing and conventions

- Issues are tracked in the tasklog MCP (the `.tasklog/` workspace in this repository), not on GitHub. See [docs/agents/issue-tracker.md](docs/agents/issue-tracker.md). The domain docs are `GLOSSARY.md` and `docs/adr/` ([docs/agents/domain.md](docs/agents/domain.md)).
- A pull request that changes a package's API adds a Change Fragment to `changes/` (see `changes/README.md`).
- Every project under `src/`, `tools/`, `tests/` and `samples/` has a `README.md` with an `Allowed references:` line that matches `eng/dependencies.json` (`DNGE0006`).

## Licence

There is no `LICENSE` file in this repository yet, so no licence is granted. This README will name the licence once one is chosen.

Created in [T3 Code](https://t3.codes).
