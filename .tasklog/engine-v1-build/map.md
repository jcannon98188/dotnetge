---
kind: map
title: DotNetGE V1 build
status: open
created: 2026-12-15
updated: 2026-12-15
---

## Destination

Build DotNetGE V1 as specified in the engine-architecture spec and ADRs 0001 to 0033: a working, oracle-tested, code-centric managed-first .NET 11 game engine, ending in a sample game and a release-candidate build. Tickets are tracer-bullet vertical slices; each is verified by the automated Oracles and Cases of ADR 0020 so an agent can iterate against a check it can run.

## Notes

## Decisions so far

- [Repo skeleton, build script and Merge Gate](tickets/01-repo-skeleton-build-script-and-merge-gate.md): Skeleton, build script and Merge Gate landed; Linux/arm64 lanes unverified locally.
- [Case model and runner](tickets/02-case-model-and-runner.md): Case model, runner and cases lane (CoreCLR/NativeAOT/WASM) landed; Linux lanes unverified.
- [Oracle manifest, fetch script and recorded-output store](tickets/03-oracle-manifest-fetch-script-and-recorded-output-store.md): Oracle manifest, fetch and recorded-output store landed (two Oracles; win-x64 verified).
- [Components, World and Entities](tickets/04-components-world-and-entities.md): Components, World and Entities landed with model-based random Cases on all three runtimes.
- [Packaging, versioning and release pipeline](tickets/53-packaging-versioning-and-release-pipeline.md): Packaging, lockstep versioning, API-tier and fragment gates, trusted-publishing release workflow landed (publish unverified).
- [RHI and null Backend](tickets/15-rhi-and-null-backend.md): RHI, validation layer and null Backend landed with 46-case conformance suite on all three runtimes.
- [Systems and deterministic scheduler](tickets/05-systems-and-deterministic-scheduler.md): Systems with declared access and deterministic scheduler landed with an Equivalence Harness.
- [Bidi, line breaking and graphemes](tickets/32-bidi-line-breaking-and-graphemes.md): Unicode segmentation and bidi landed, exact on conformance corpora (CoreCLR host shows 4 skips to investigate).
- [GUI layout engine](tickets/35-gui-layout-engine.md): GUI flexbox layout engine landed, matching recorded Chromium output on non-text fixtures.
- [Headless Game host](tickets/06-headless-game-host.md): Headless Game host with virtual clock, catch-up cap and multi-World support landed.
- [Snapshot and the World-owned text store](tickets/07-snapshot-and-the-world-owned-text-store.md): Snapshot/restore and World-owned text store landed with restore-equivalence Cases.
- [Font parser and Latin shaping](tickets/30-font-parser-and-latin-shaping.md): Font parser and Latin shaper landed with zero diffs against recorded HarfBuzz output.
- [Requirements and start-up path](tickets/16-requirements-and-start-up-path.md): Requirements generator and start-up path with Reason Codes landed (16 Cases on all runtimes).
- [Platform Layer Conformance Suite and out-of-tree sample](tickets/10-platform-layer-conformance-suite-and-out-of-tree-sample.md): Platform Layer Conformance Suite and out-of-tree stub sample landed; defects caught.
- [Change Versions and Prediction Sets](tickets/08-change-versions-and-prediction-sets.md): Change Versions and Prediction Sets landed with model-checked filters and re-simulation Cases.
- [Content Packs, bake and async loader](tickets/11-content-packs-bake-and-async-loader.md): Content Packs, bake and budgeted async loader landed with 39 Cases on all runtimes.
- [Recordings and replay](tickets/09-recordings-and-replay.md): Recordings and replay landed; recorder absent from Release builds; 17 Cases on all runtimes.
- [WGSL front-end and IR](tickets/17-wgsl-front-end-and-ir.md): WGSL front-end and IR landed; agrees with Tint on 3816/3888 corpus programs with exact divergence list.
- [Audio Service and offline mixing](tickets/45-audio-service-and-offline-mixing.md): Audio Service and offline mixing landed; 55 Cases on all runtimes, no real device.
- [Browser Platform Layer](tickets/27-browser-platform-layer.md): Browser Platform Layer landed; conformance 16/16 in headless Chromium, worker and same-thread.
- [Scenes](tickets/12-scenes.md): Scenes landed; 49 Cases on all runtimes covering bake, spawn, overrides, DNGESC diagnostics and byte-identical re-bake.
- [SDL3 bindings and desktop Platform Layer](tickets/13-sdl3-bindings-and-desktop-platform-layer.md): SDL3 bindings and desktop Platform Layer landed; conformance on dummy driver, Windows real window verified once; Linux unverified.
- [BC texture baking](tickets/23-bc-texture-baking.md): BC texture baking landed; byte-identical encodes, PSNR-bounded decodes; not hardware-verified.
- [Physics2D](tickets/39-physics2d.md): Physics2D landed as a Box2D port; 109 Cases on CoreCLR; recordings not drift-checked, AOT/WASM unverified.
- [Input Service](tickets/14-input-service.md): Input Service landed; 73 Cases, deterministic Actions from Recordings; real gamepad/touch emission from platform layers not yet wired.
- [SPIR-V backend, variants and generated layouts](tickets/18-spir-v-backend-variants-and-generated-layouts.md): SPIR-V backend, Variant selection and generated layouts landed; spirv-val validated; MSBuild embedding task and CI spirv-val install outstanding.
- [Transport, loopback and replication](tickets/48-transport-loopback-and-replication.md): Loopback Transport and replication; Net 27/27 and loopback conformance 15/15 on all three lanes; prediction and later layers deferred.
- [Dev launcher and HMR](tickets/51-dev-launcher-and-hmr.md): Dev launcher with state-preserving HMR and component migration; real-window and multi-World reload unverified.
- [Vulkan bindings and Backend](tickets/19-vulkan-bindings-and-backend.md): Vulkan bindings and Backend; 72/72 conformance on a real GPU; software-adapter CI and Linux presentation unverified.
- [Prediction and lag compensation](tickets/50-prediction-and-lag-compensation.md): Prediction, reconciliation and lag compensation; 8 new Net Cases; interpolation not included.
- [Managed DXIL backend](tickets/25-managed-dxil-backend.md): Managed DXIL backend validated by dxv and dxc-parts; WARP runs compute only; several WGSL constructs declined.
- [First pixels](tickets/20-first-pixels.md): First pixels: triangle goldens and Tint differential on lavapipe and RTX; hosted Linux lanes unverified.
- [Browser Backend](tickets/28-browser-backend.md): Browser WebGPU Backend; 72/72 conformance in headless Chromium; canvas presentation and hardware GPU untested.
- [Asset and shader reload](tickets/52-asset-and-shader-reload.md): Asset and shader reload keeping AssetRef valid; launcher --content run only under tests.
- [UDP and WebSocket Transports](tickets/49-udp-and-websocket-transports.md): UDP and WebSocket Transports; conformance 15/15 and 14/15; browser connection and non-Windows untested.
- [Browser publish and Chromium lane](tickets/29-browser-publish-and-chromium-lane.md): Browser publish (Mono AOT), Boot Manifest, budget check (DNGE0410/0411) and Chromium lane; Windows-verified only, Linux CI untested.
- [Glyph Atlases and text rendering](tickets/33-glyph-atlases-and-text-rendering.md): Glyph Atlases and text rendering: managed FreeType-parity rasteriser, bitmap and MTSDF atlases, cached Layout Service; Latin/LTR shaping only.
- [Render foundation and 2D Renderer](tickets/21-render-foundation-and-2d-renderer.md): 2D Renderer foundation: batched sprite rendering, cameras, Transform interpolation; goldens on lavapipe; no BC atlases, viewport/scissor or Y-sort yet.
- [Hardware Lane and nightly](tickets/54-hardware-lane-and-nightly.md): Hardware Lane and nightly: real-GPU suites, fresh-seed nightly with drift and benchmark checks, release gated on Hardware Lane for the exact commit; workflows not yet run on GitHub.
- [Physics3D](tickets/40-physics3d.md): Physics3D (Jolt-parity rigid bodies, SIMD, character controller); arm64 and Jolt drift pinning unverified, joint springs and some motors missing.
- [Animation sampling and Sprite Clips](tickets/42-animation-sampling-and-sprite-clips.md): Animation sampling and Sprite Clips, 54 Cases on CoreCLR/AOT/WASM (merge bd93e3a)
- [D3D12 Backend](tickets/26-d3d12-backend.md): D3D12 Backend, 72/72 Conformance on WARP and NVIDIA; hand-written bindings, no presentation (merge 474b37a)
- [Retained GUI](tickets/36-retained-gui.md): Retained GUI: Style and Theme, GUI Renderer and scene image Cases (merge 4bbe72c)
- [3D Renderer](tickets/24-3d-renderer.md): 3D Renderer: glTF import, PBR shader, shadow map, 34 Renderer3D Cases (merge b32ba1f)
- [Text assets and localisation](tickets/34-text-assets-and-localisation.md): Text assets and localisation: typed Strings catalogue, LocaleService, CLDR plurals, 50 Cases (merge 9125026)
- [Particles](tickets/41-particles.md): Particles: 37 Cases on CoreCLR/AOT/WASM, Vulkan and D3D12 slot comparison (merge c576eed)
- [GUI tweens](tickets/44-gui-tweens.md): GUI tweens on unscaled time, GuiLayout 73 and GuiRenderer 29 Cases on all three lanes (merge 360696b)
- [2D tilemaps and lighting](tickets/22-2d-tilemaps-and-lighting.md): 2D tilemaps (ortho, iso, hex) and 2D lighting, goldens on lavapipe, Images.Vulkan 54 (merge bf43fa9)
- [Audio output Backends](tickets/47-audio-output-backends.md): Audio output Backends: SDL3 Software Backend and WebAudio Backend, Audio 76 and Audio.Browser 9 Cases (merge 7ddfb32)
- [Skeletal animation, skinning, morph targets and IK](tickets/43-skeletal-animation-skinning-morph-targets-and-ik.md): Skeletal animation, skinning, morph targets and IK; Animation 83, Renderer3D 53 Cases on all three lanes (merge 2328210)
- [Text input editing](tickets/38-text-input-editing.md): Text input editing: 26 TextEditing Cases match Chromium contenteditable; GUI wiring and Composition deferred (merge c8a5eed)
- [Debug UI](tickets/37-debug-ui.md): Debug UI: frame-time, world inspector and entity browser panels, 39 Cases, Release assembly has no types (merge de41f94)
- [Remaining script shaping](tickets/31-remaining-script-shaping.md): Hebrew, Arabic/Syriac, Thai/Lao engines gated; Indic/Khmer/Myanmar/USE/Hangul not built.
- [FLAC, Vorbis and streaming](tickets/46-flac-vorbis-and-streaming.md): FLAC/Vorbis decoders and audio streaming; WebAudio streaming not implemented.
- [Sample game and release candidate](tickets/55-sample-game-and-release-candidate.md): Crate Dash sample merged; offline render and replay only, no live presentation or real release run.
- [Graphics Service and Vulkan window presentation](tickets/56-graphics-service-and-vulkan-window-presentation.md): Graphics Service and Vulkan live window presentation, engine shaders compiled at build time.
- [D3D12 window presentation](tickets/57-d3d12-window-presentation.md): D3D12 live presentation and blending; debug layer and 2D/3D scenes unverified.
- [Browser canvas presentation](tickets/58-browser-canvas-presentation.md): Browser canvas presentation and browser audio hook; golden on SwiftShader only.
- [Sample game presented live on desktop and in the browser](tickets/59-sample-game-presented-live-on-desktop-and-in-the-browser.md): Crate Dash live on Vulkan, D3D12 and browser; release-candidate dry run, real tag unproven.

## Not yet specified

## Out of scope
