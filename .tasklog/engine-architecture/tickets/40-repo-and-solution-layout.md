---
kind: ticket
title: Repo and solution layout
status: resolved
type: grilling
blocked_by: [27, 28, 30, 36]
created: 2026-12-11
updated: 2026-12-15T00:52:17Z
---

## Question

Decide the repository and solution layout once the packages are known.

Questions to settle:
- The package and project list: core, the binding generator, the SDL3 asset packages (ADR 0007), the Backend packages (ADR 0008), the Shader Compiler with its MSBuild task and the reflection source generator (ADR 0009), the optional 2D, 3D and GUI Renderer packages (ADRs 0010 and 0012), the particle package (ADR 0014), the shared text package with its Unicode-data and CLDR source generators (ADR 0015), the separate Debug UI package, the networking package, and the audio and physics packages once decided.
- Dependency rules between packages, and how they are enforced.
- Where tests, spikes, samples and generated code live, and how a solution builds on Windows and Linux.
- How out-of-tree Backends and Platform Layers build against the repo.
- Layout choices that suit agent-built work: small projects, fast incremental builds, clear ownership boundaries.

## Comments

From the physics decision (ADR 0019): physics is two optional packages, Physics2D and Physics3D, over a thin shared foundation package (layers and masks, materials, Contact Events, System Set conventions).
From the content formats decision (ADR 0023): the build gains importers (glTF, Tiled, TexturePacker and Aseprite JSON), an atlas packer, a managed BC encoder, a hull builder, a tile-shape merger and a JSON Schema generator, and the build order is shader compile, C# compile, content bake, pack. Decide where these live and which are separate build-time packages.
From the CI decision (ADR 0027): the layout must place the one repo build script every CI lane wraps, the GitHub Actions workflow files, the Oracle cache, and the benchmark history store for the self-hosted runner. V1 builds `win-x64` and `linux-x64` only. How large Recordings and Recorded Oracle Outputs are stored is still open here (ADR 0020).
From the animation decision (ADR 0028): the layout must place an optional Animation package, a shared sampling library (curves, easing, keyframe sampling, loop and time maths; no Components or Systems) that both the Animation and GUI packages reference, and the Skeleton, Clip and Sprite Clip importers. The shared rendering foundation must own the `Sprite`, `SkinnedMesh` and `MorphWeights` Components and the Skin Palette contract so Animation never references a Renderer.

## Answer

One monorepo with one `DotNetGE.slnx`; every ADR-named package is one runtime assembly `DotNetGE.<Name>` under `src/` (about 40 projects, listed in ADR 0029), with build-time code under `tools/`, repo-only tests under `tests/`, `samples/`, `eng/` and `docs/`.

Decisions (all recorded in ADR 0029, with ADRs 0006, 0010, 0019, 0020 and 0027 amended and three glossary terms added):
- Core is one assembly plus `Core.Generators`; the Transform family and the Input Service live in `Core` (ADR 0010 amended).
- Generated bindings are three committed assemblies (`Bindings.Sdl3`, `.Vulkan`, `.D3D12`) with a drift check.
- Browser-only mechanisms are confined to the browser family (`Platform.Browser`, `Rhi.WebGpu`, `Audio.Browser`, `Net.Browser`), enforced by a banned-API rule (ADR 0006 amended).
- The GUI splits into `Text`, `Gui`, `Gui.Renderer` and `DebugUi`, with `Sampling` shared by `Gui` and `Animation`; physics' shared foundation is `Physics.Common`.
- Dependencies are a deny-by-default allow-list in `eng/dependencies.json`, checked by an architecture test in the Merge Gate, with a README required per project; no tier numbers.
- Build-time tools: `Tools.Bindgen`, `Shaders.Compiler`, `Shaders.Build`, `Content.Build`, `Content.Importers`, `Content.Processors`, `Tools.JsonSchema`, `Tools.DevLauncher`. No `src/` project references `tools/`, and no tool references a package that ships baked content.
- `DotNetGE.Sdk` plus `Launcher.Generators` wire games to the shader and content build, analyzers and the Release compile-out of Debug UI, the recorder and the Particle readback hook.
- Shipped test packages are `Testing.Cases` and one `Conformance.*` per SPI; out-of-tree Backends and Platform Layers reference published packages only, proven by an out-of-tree sample built against packed `.nupkg` files.
- Samples use `<Name>.Game`, `<Name>.Launcher.<Platform>` and `<Name>.Server`.
- One managed build program `eng/Build` with `build.cmd` and `build.sh` shims; `net11.0` everywhere except `netstandard2.0` generators, analyzers and the MSBuild task; both OSes build the whole solution.
- Recordings and Recorded Oracle Outputs under about 1 MB are committed, larger corpora go in a hash-pinned store fetched like Oracles, with no Git LFS; the Oracle cache is `eng/oracles/.cache/` and benchmark history is an orphan `benchmarks` branch.
- Engine packages bake their own content at pack time with the same tools as a game.
