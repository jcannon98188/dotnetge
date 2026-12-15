---
kind: spec
title: DotNetGE engine architecture
status: open
created: 2026-12-11
updated: 2026-12-11
---

## Problem Statement

People who want to make 2D and 3D games in C# face a poor choice. MonoGame-style frameworks are code-centric but wrap native libraries and lean on reflection, so they cannot be NativeAOT-compiled or trimmed cleanly and have no story for the browser. Editor-driven engines bring their own tooling, scripting layer and workflow, which a developer who wants to write ordinary C# does not want. None of them offers one coherent, code-first, managed-end-to-end design that covers the Game loop, an ECS-style split, rendering on Vulkan, DX12 and WebGPU, a GUI, text, physics, audio, networking, input and an asset pipeline, and that runs on Windows, Linux and the browser.

There is a second problem for the project itself: the engine will be implemented almost entirely by AI coding agents, with no human writing the implementation. An agent can only iterate against a check it can run, so the design has to be specified decision by decision and be verifiable by automated Oracles, not by a human reading the result. Without a locked, recorded architecture, build work cannot be planned or divided among agents without them contradicting each other.

## Solution

DotNetGE is an open-source, code-centric .NET 11 game engine, as close to 100% managed C# as possible, that a game author uses much as they would use MonoGame, with an ECS-style split underneath. A Game is hosted by a Platform Layer that drives it one Frame at a time; gameplay lives in generated Systems over unmanaged-struct Components in one or more Worlds. The engine and any game built on it are NativeAOT- and trim-safe because there is no reflection: source generators do that work at build time. The one accepted native exception on desktop is SDL3, bound by our own generator.

V1 ships on Windows, Linux and the browser (Chromium, on Mono WASM with the Game hosted in a Web Worker). Rendering goes through an own WebGPU-shaped RHI over Vulkan, D3D12 and browser WebGPU Backends, with shaders written in WGSL and compiled by our own managed Shader Compiler. Separate optional packages provide 2D and 3D Renderers, an ECS-native GUI with a Debug UI, a managed text stack, physics, particles, animation, audio, server-authoritative networking and an Input Service. Content is authored in text or interchange formats and baked per Target Profile into Content Packs. HMR is a dev-time whole-module reload on desktop.

macOS and Metal, iOS, Android and consoles are designed for and recorded (ADRs 0032 and 0033) but not built or tested in V1, so nothing in V1 precludes them. The whole design is recorded as 33 ADRs and a glossary so that build work can be planned from it, and every subsystem has an automated Oracle so agents can build and verify it without a human in the loop.

## User Stories

**Game author: core and ECS**

1. As a game author, I want a MonoGame-recognisable Game host that I configure in code, so that I can start without learning an editor or a scripting language.
2. As a game author, I want gameplay to live in Systems across five Phases (Startup, FixedUpdate, Update, Render, Shutdown), so that the order of my logic is explicit.
3. As a game author, I want fixed updates at a configurable rate (default 60 Hz) plus a variable update with an Interpolation Alpha, so that simulation is stable and rendering is smooth.
4. As a game author, I want the fixed-step catch-up capped with excess time dropped, so that a stall or a thermal throttle slows the Game instead of spiralling.
5. As a game author, I want Components to be plain unmanaged structs stored in archetype chunks, so that iteration is fast and saves are a memory copy.
6. As a game author, I want Systems written as attributed methods with declared read and write access, so that the engine can schedule them without my writing synchronisation.
7. As a game author, I want scheduling to give the same result as running Systems serially, so that parallelism never changes behaviour.
8. As a game author, I want deferred Command Buffers for structural changes, so that I can create and destroy Entities safely inside Systems.
9. As a game author, I want 64-bit World-local Entity handles, so that stale handles are detectable and never silently reused.
10. As a game author, I want multiple Worlds in one Game, so that I can keep a menu, a simulation and a preview apart.
11. As a game author, I want Services injected into Systems, so that I do not use global singletons.
12. As a game author, I want managed data such as text to live in a World-owned store behind a handle, so that Components stay unmanaged and Snapshots and replication still work.
13. As a game author, I want Scenes as stored sets of Entities I can spawn, so that I can build levels from data.
14. As a game author, I want a headless Game with manual stepping, so that I can run tests and dedicated servers with no window or GPU.
15. As a game author, I want per-platform launchers chosen at build time, so that one Game builds for Windows, Linux and the browser.

**Game author: rendering, shaders and 2D/3D**

16. As a game author, I want a 2D Renderer with sprites, shader lighting and orthogonal, isometric and hex tilemaps, so that I can make 2D games without extra packages.
17. As a game author, I want a 3D Renderer with forward PBR and shadows, so that I can make 3D games.
18. As a game author, I want one 3D-capable Transform family (Y-up, right-handed) with opt-in interpolation, so that 2D and 3D share conventions.
19. As a game author, I want to write shaders in standard WGSL with imports and variant conditions, so that I use a documented language.
20. As a game author, I want my shader to compile at build time and fail the build on a mistake, so that errors never reach a player.
21. As a game author, I want a generated variant selector and generated binding layouts, so that I never hand-write layout code.
22. As a game author, I want GPU particles with Emitter Definitions as assets, so that I can add effects at a fixed, budgeted cost.
23. As a game author, I want sprite, skeletal and GUI-tween animation with Sprite Clips, skinning, morph targets and basic IK, so that characters and interfaces can move.
24. As a game author, I want to declare the Features and Limits my Game requires, so that it fails with a clear reason before running on hardware that cannot support it.
25. As a game author, I want optional Features to toggle shader variants, so that my Game scales to the hardware instead of refusing it.

**Game author: GUI, text and input**

26. As a game author, I want a retained GUI whose nodes are Entities, with flexbox-style layout and Themes, so that interfaces use the same tools as the rest of the Game.
27. As a game author, I want GUI Events instead of callbacks, so that GUI logic stays in Systems.
28. As a game author, I want focus navigation by pointer, touch, keyboard and gamepad, so that interfaces are usable on every input device.
29. As a game author, I want an immediate-mode Debug UI stripped from Release builds, so that I can build tools without shipping them.
30. As a game author, I want correct text in every script, including shaping, bidirectional text and line breaking, so that localised games render properly.
31. As a game author, I want string tables per locale with a typed key catalogue and run-time locale switching, so that I can localise a Game with compile-time checked keys.
32. As a game author, I want rich text through plain-data spans and message markup, so that I can style text without a markup parser in my Game.
33. As a game author, I want text input with IME composition, selection, undo and clipboard, so that players can type in any language.
34. As a game author, I want to declare Actions in code and read them per Local Player, so that my gameplay is independent of devices.
35. As a game author, I want rebinding with persistent Binding Overrides and built-in Gestures, so that players can customise controls.
36. As a game author, I want gamepad rumble and pointer lock to be addressed to a player, so that feedback goes to the right device.

**Game author: content, assets, audio, physics, networking**

37. As a game author, I want assets identified by path and held as typed references, so that a wrong asset type is a compile error and references survive rebuilds.
38. As a game author, I want content authored in one text syntax or in PNG, glTF and Tiled, so that I can use standard tools.
39. As a game author, I want my content baked per Target Profile into Content Packs, so that each platform ships only what it needs.
40. As a game author, I want a budgeted asynchronous loader with Asset Sets, so that loading never stalls a Frame.
41. As a game author, I want dev-time asset and shader reload that keeps handles stable, so that I can iterate without restarting.
42. As a game author, I want an Audio Service with Buses, cosmetic Voices and WAV, FLAC and Vorbis support, so that sound works the same on desktop and in the browser.
43. As a game author, I want audio to pause correctly when the platform suspends or interrupts output, so that sound never plays into a suspended Game.
44. As a game author, I want 2D and 3D physics as optional packages whose Body state is ordinary Components, so that physics is saved, replicated and tested like any other data.
45. As a game author, I want physics stepped once per Fixed Update, so that simulation is deterministic and predictable.
46. As a game author, I want opt-in replicated Components and message Events, so that I add multiplayer without a separate networking model.
47. As a game author, I want a server-authoritative model with delta replication, automatic prediction and lag compensation, so that multiplayer feels responsive.
48. As a game author, I want a loopback Transport, so that I can test networked gameplay in one process.

**Game author: platform and lifecycle**

49. As a game author, I want a final Frame on suspend with durable atomic Storage writes, so that I can save before the OS freezes or kills the process.
50. As a game author, I want events for memory warnings and thermal state, so that I can shed work when the device needs it.
51. As a game author, I want a Frame Request carrying time from the layer's own clock, so that my Game never reads a clock and stays reproducible.
52. As a game author, I want one flat Input Batch of input and lifecycle events per Frame, so that input is identical on every layer.
53. As a game author, I want path-free asynchronous Storage Areas for user data and cache, so that saves work in the browser and on locked-down platforms.
54. As a game author, I want a clear start-up failure message with a reason code when the machine cannot run my Game, so that players know why.
55. As a game author, I want hot reload of my Game Module with state restored from a Snapshot, so that I can change code without losing my place.
56. As a game author, I want a single `DotNetGE.Sdk` project type, so that my Game gets the analyzers, generators and launchers by default.

**Game author in the browser**

57. As a game author, I want my Game to run in a Web Worker on Mono WASM, so that a heavy Game does not block the page.
58. As a game author, I want a same-thread fallback, so that the Game still runs where the worker path fails.
59. As a game author, I want input posted at event time, so that input latency in the browser is minimal.
60. As a game author, I want the browser Backend to replay one packed command stream per Frame, so that the JS boundary stays cheap.

**SPI implementers**

61. As a Backend author, I want a documented, public but unstable Backend SPI, so that I can implement a graphics API outside the repo.
62. As a Platform Layer author, I want a data-in, commands-out contract with a published Conformance Suite, so that I can prove my layer is correct.
63. As a Transport author, I want a Transport interface and Conformance Suite, so that I can add a network transport.
64. As an SPI implementer, I want exact-version pinning with an Interface Version, so that I know which engine version my implementation targets.
65. As an SPI implementer, I want a sample out-of-tree Backend and layer built from published packages only, so that I can copy a working structure.

**Contributors and agents**

66. As an implementing agent, I want every subsystem to have an automated Oracle, so that I can iterate against a check I can run.
67. As an implementing agent, I want a single command that fetches the pinned native Oracles into a cache, so that I can run comparisons locally.
68. As an implementing agent, I want committed Recorded Oracle Outputs for cheap pure Oracles, so that I can run comparisons with no native tool installed.
69. As an implementing agent, I want named tolerances beside each approximate test, so that loosening one is a visible, justified act.
70. As an implementing agent, I want failing random seeds printed with a rerun command and committed as regression cases, so that I can reproduce any failure.
71. As an implementing agent, I want a glossary and ADRs that name every concept and decision, so that I never invent a second word for something.
72. As an implementing agent, I want a deny-by-default dependency allow-list checked in the Merge Gate, so that package boundaries cannot erode by accident.
73. As a contributor, I want one monorepo and one solution with one assembly per package, so that the layout matches the ADRs.
74. As a contributor, I want a managed build script instead of shell scripts, so that builds work the same on Windows and Linux.
75. As a contributor, I want analyzers that ban reflection and dynamic code in runtime packages, so that NativeAOT safety is enforced by the build.

**Maintainers and release**

76. As a maintainer, I want all packages to share one Engine Version released in lockstep, so that users never mix incompatible packages.
77. As a maintainer, I want Stable and Unstable API tiers with 0.x until 1.0, so that I can promise stability only where it exists.
78. As a maintainer, I want Change Fragments enforced by the Merge Gate, so that every user-visible change is documented.
79. As a maintainer, I want releases from nuget.org through trusted publishing, so that publishing needs no stored secret.
80. As a maintainer, I want a deterministic Merge Gate on hosted Windows and Linux runners (x64 plus arm64 Linux), so that every merge is checked without owning hardware.
81. As a maintainer, I want nightly fresh-seed runs, drift checks and wall-clock benchmarks, so that slow regressions surface.
82. As a maintainer, I want a self-hosted Hardware Lane required green on the exact release commit, so that no release ships without real-GPU evidence.

**Players (indirectly)**

83. As a player, I want a Game to start fast and run at a steady frame rate on my machine, so that it feels good.
84. As a player, I want my save to survive the app being killed in the background, so that I do not lose progress.
85. As a player, I want to rebind controls and switch language at run time, so that the Game fits me.
86. As a player on an unsupported machine, I want a plain explanation instead of a crash, so that I know what to do.
87. As a player in the browser, I want the Game to start without any plug-in or special headers, so that I can just open a link.

**Future platforms (designed for)**

88. As a future macOS contributor, I want a Metal Backend to fit the existing Backend SPI unchanged, so that I only write the Backend.
89. As a future mobile contributor, I want lifecycle, Surface and compression additions already in the contract, so that I do not have to redesign it.
90. As a future console porter, I want the Backend and Platform Layer SPIs to be public, so that a port can live outside the repo under an NDA.

## Implementation Decisions

Every decision below is settled and recorded in the ADRs named; this section is the index a build plan starts from. Vocabulary is defined in the glossary. Where an ADR and this section differ, the ADR wins.

**Standing constraints (all packages)**
- Managed-first. The native boundary is the OS and driver API surface, reached through our own generated bindings (function pointers and source generators, ADR 0007). The single accepted native dependency on desktop is SDL3, pinned to tagged releases and shipped per runtime identifier; every other native dependency needs a recorded decision.
- No reflection. Engine and Games are NativeAOT- and trim-safe; source generators replace reflection (ADR 0006). Only the dev-time HMR launcher may use the JIT and reflection-like loading. No engine hot path may depend on the JIT or on a fast interpreter fallback.
- V1 platforms are Windows, Linux and Chromium browsers; every decision is also checked against macOS, mobile and consoles and must not preclude them. Safari and iOS browsers are not supported; Firefox is conditional on the worker-hosted design working there and is dropped otherwise, with no design change made for it.
- Built by agents: designs with strong automated Oracles are preferred.

**Core, Game host and ECS (ADRs 0001 to 0003, 0013, 0018)**
- The Platform Layer owns the loop and calls the Game once per Frame; the Game never reads a clock. Gameplay is Systems in five Phases, with a fixed update (default 60 Hz, a capped number per Frame with excess time dropped), a variable update and an Interpolation Alpha, plus an `Input` Phase for the Input Service.
- Components are unmanaged structs in raw archetype chunks. Systems are generated from attributed methods with declared access, scheduled deterministically as if serial. Structural change goes through Command Buffers. Entity handles are 64-bit and World-local. Multiple Worlds are supported; World is the only container, and a Scene is a stored Entity set spawned into a World.
- Columns carry a World-wide 64-bit Change Version with a public `Changed` filter; a Prediction Set is re-run by an Exclusive System over a precompiled sub-schedule, rewinding what it writes from a per-tick ring.
- Managed data lives in a World-owned, kind-generic store of immutable values; V1 ships the text kind, addressed by a 64-bit generational handle, freed by a count-triggered reachability sweep and included in the Snapshot and in replication by value.

**Platform Layer, input and lifecycle (ADRs 0007, 0016, 0031, 0033)**
- The contract is data in per Frame (a Frame Request with a layer-clock timestamp and Surface, plus a flat blittable Input Batch of input and lifecycle events) and recorded Platform Commands out, with no synchronous platform calls and one Game thread. The Surface is a plain value with size, display scale, orientation, physical DPI, refresh hint, safe-area insets and a generation number. Storage Areas are path-free, asynchronous, with write completion and atomic replace.
- Layers: desktop is SDL3 (with the desktop layer's own pump), browser is our own DOM Shim plus Worker Host, headless is a managed, native-free reference layer with a virtual clock. The SPI is public and unstable.
- Mobile-ready lifecycle (designed, not built): `Suspending` in one final Frame with the OS grace period held until Storage writes complete, `Resumed`, `Terminating`, `MemoryWarning`, `ThermalStateChanged`, a presentation-rate Command, a non-blocking `Run`. The Snapshot is never a save format.
- The Input Service routes input in the Input Phase, splits it into per-tick Input Snapshots, and exposes code-declared, generator-emitted Actions from a per-World, per-Local-Player Action State Resource, with Action Maps, a fixed Binding set, engine-owned rebinding with Binding Overrides, built-in Gestures, player-addressed rumble and pointer lock, and injection for remote input.

**Rendering and shaders (ADRs 0008 to 0011, 0014, 0022, 0033)**
- An own WebGPU-shaped RHI over Vulkan (the reference), D3D12, browser WebGPU (through one packed Command Stream per Frame) and a null Backend; generational GPU handles, automatic barriers, per-System parallel Command Encoders, one Graphics Service, the WebGPU defaults as the Baseline with optional Features, no GL or WebGL, no compat mode, and an unstable out-of-tree Backend SPI.
- Shaders are WGSL (plus imports and variant conditions) compiled by our own managed Shader Compiler to SPIR-V, DXIL, WGSL and, later, MSL, at build time and in the dev launcher only. D3D12 is the Windows default only once the managed DXIL backend passes its gates; until then Vulkan is the default.
- Requirements (Features, Limits) are assembly attributes merged by one generator, checked at build time against the linked Backends and at start-up against the adapter, with seven Reason Codes and a Boot Manifest for the browser. Device loss is fatal; surface loss is recoverable inside the Graphics Service.
- Rendering is a shared foundation plus separate optional 2D and 3D Renderers (no render graph in V1), a third optional GUI Renderer, one 3D-capable Transform family and optional particles (cosmetic, GPU-simulated, never in Snapshots or replication).

**GUI, text and input editing (ADRs 0012, 0015, 0024, 0026)**
- GUI is two layers: an ECS-native retained GUI (nodes are Entities, flexbox-style layout defined as CSS-identical for supported properties, Style and Theme assets, Events, first-class focus navigation) and an injected immediate-mode Debug UI stripped from Release.
- Text is our own managed stack: font parser, GSUB and GPOS and per-script shaping for the dedicated HarfBuzz scripts, bidi, line breaking and graphemes, on-demand two-mode Glyph Atlases (bitmap and MTSDF), no OS fonts, a cached layout Service over the World text store, and our own source-generated CLDR localisation on invariant globalization. Text assets are font families and stacks, per-locale String Tables and plain-data spans.
- Text input commits each edit as a new immutable stored value; caret, selection and scroll are Components while Composition and undo are GUI Service state.

**Content and assets (ADRs 0017, 0023)**
- Assets are identified by a path-derived 64-bit Asset Id held as a typed reference, baked per Target Profile into range-readable Content Packs read through a read-only async Content Area, and loaded by a budgeted asynchronous pipeline with refcounted Asset Sets and state published once per Frame.
- Authoring uses one JSON-with-comments syntax or PNG, glTF and Tiled; sub-assets use fragment ids; Scenes bake after the C# compile and spawn through the Command Buffer; texture compression is one block format per profile (BC for the V1 profiles, an open set for later).

**Optional gameplay packages (ADRs 0005, 0014, 0019, 0025, 0028)**
- Physics2D and Physics3D are our own managed engines whose authoritative state is ECS Components, with a derived Physics Scene, one step per Fixed Update, serial-equivalent and scalar-identical SIMD, inside the Prediction Set; native engines are test Oracles only.
- Audio resolves every Voice Game-side and drives thin Audio Backends (managed Software mixer, WebAudio, Null, Offline) with our own WAV, FLAC and Vorbis decoders, a baked Mixer asset of Buses and a browser Audio Lock.
- Animation is cosmetic and evaluated into a derived Pose cache (sprite, skeletal and GUI-tween drivers, CPU pose and palette skinning, morph targets, IK).
- Networking is server-authoritative replication: opt-in `[Replicated]` Components with Network Ids, `[NetMessage]` Events, managed UDP natively and WebSocket-only in the browser, delta replication from Change Versions, a loopback Transport, automatic value-only prediction and server lag compensation.

**Browser (ADRs 0006, 0021)**
- .NET 11 single-threaded Mono (AOT on publish, interpreter in dev) with the Game and WebGPU rendering in a dedicated Web Worker behind a versioned message protocol and a same-thread fallback; no cross-origin isolation required; input posted at event time; a memory budget of about 512 MB; CoreCLR-WASM is the .NET 12 successor.

**HMR (ADR 0004)**
- Whole-Game-Module reload in a collectible ALC with Snapshot restore, desktop dev launcher only, transactional at a Frame boundary, migration through descriptor diffs and authored converters; assets and shaders reload independently behind stable handles.

**Repo, build, CI and release (ADRs 0020, 0027, 0029, 0030)**
- One monorepo, one solution, one assembly per package, a deny-by-default dependency allow-list, a `DotNetGE.Sdk` for games, a managed build script, and out-of-tree SPI implementers proven by a sample built from published packages only.
- CI is GitHub Actions: a deterministic Merge Gate on hosted x64 Windows and Linux plus an arm64 Linux lane (analyzers and the extended banned-API list, headless suites on CoreCLR, NativeAOT and Mono WASM, NativeAOT publish, hardware-free Shader gates, software-adapter image tests, headless Chromium, deterministic budgets); nightly fresh seeds, drift checks, CoreCLR-WASM smoke and benchmarks; one self-hosted GPU Hardware Lane required green on the exact release commit.
- All packages share one Engine Version in lockstep, with Stable and Unstable API tiers (0.x until 1.0), strict format and peer version matching, nuget.org through trusted publishing and Change Fragments enforced by the Merge Gate.

**Designed for, not built in V1 (ADRs 0032 and 0033)**
- macOS: an Apple-silicon-only Metal Backend over the unchanged Backend SPI, our own generated `objc_msgSend` bindings, text MSL compiled on the device, verified only through an evidence-only Mac Lane.
- Mobile and consoles: the append-only lifecycle and Surface contract above, ASTC and ETC2 reserved Features, no iOS or Android runtime identifiers or packs, mobile Launchers built outside the Merge Gate, store rules (Apple 2.5.2, Play 16 KB pages and size limits) recorded as constraints.

## Testing Decisions

The testing strategy is settled in ADR 0020 (oracle-first), with lanes and gates in ADR 0027. This section restates it as the spec's testing contract.

**What makes a good test.** A test exercises external behaviour only: what a Game, a Platform Layer or a Backend observes through a public contract, never an internal data structure or call sequence. Every test is checked against an automated Oracle: a native tool (the SPIR-V validator, the DXC validator, Tint and naga, HarfBuzz, FreeType, Box2D v3, Jolt, headless Chromium, the Unicode conformance files), a specification corpus, a deliberately naive test-only reference model, or an equivalence check between two configurations of our own code. A test never depends on a human reading the result. Every approximate comparison has a named tolerance recorded beside it (tightening needs no review, loosening needs a recorded reason). Random inputs log their seed and print a one-line rerun command, and a failing seed is shrunk where practical and committed as a permanent regression case. There is no silent update path for an Oracle comparison.

**The two seams.** Following the preference for the fewest and highest seams, the spec names two existing seams and adds none:
1. **The headless Platform Layer seam.** A whole Game is driven through the Platform Layer contract: Frame Requests and Input Batches in, recorded Platform Commands and World-hash checkpoints out, on the headless layer's virtual clock over the null Backend. Recordings (a start state, ordered Frame Requests and Input Batches, optional expected Commands and checkpoints) are committed regression tests, and the Equivalence Harness replays any scenario or Recording under serial and parallel scheduling, scalar and SIMD paths, and Snapshot restore or same-module Reload, comparing World bytes or a hash every Frame on one platform (only tolerances and invariants across CoreCLR, NativeAOT and Mono WASM). This seam covers the ECS and scheduler, Snapshot, Scenes and asset loading, physics, GUI layout and text input, text, Input Service, audio command output, particles' bookkeeping, animation poses, networking and HMR behaviour.
2. **The Backend SPI Conformance Suite plus the Shader Compiler gates.** Anything that needs a GPU or a compiled shader is checked through the capability-tagged Backend suite (API-semantics Cases on the null Backend, result Cases and per-Feature Cases on real Backends, fake Backends for Requirement checks), the five Shader Compiler gates (accept and reject agreement with Tint and naga, the SPIR-V validator, the DXIL gate, execution differentials on the same adapter, a random WGSL program generator), and image tests on real Backends over software adapters compared with goldens from the Vulkan reference Backend.

Conformance Suites for the Platform Layer, Backend and Transport SPIs ship as packages so out-of-tree implementers run the same Cases; suites for engine internals stay in the repo.

**Which modules are tested, and how.**
- ECS, Text Store and Asset Sets against naive reference models with random operation sequences; Snapshot and Reload by round trip and continuation checks; scheduling by the Equivalence Harness.
- Source generators by golden generated-source tests; the bake by byte-identical re-bakes and bake-then-load round trips; every importer against its source format's published schema and sample corpus.
- Text against the Unicode files exactly, HarfBuzz with zero diffs plus a committed justified allowlist, and ratcheting tolerances against FreeType rasters; GUI layout against headless Chromium (seeded from Yoga's fixtures); text editing against Chromium `contenteditable`.
- Physics against Box2D v3 and Jolt manifolds and reference models; particles against a reference simulator through a test-only readback hook compiled out of Release builds; audio against its own oracles and tolerances (ADR 0025); replication by a convergence property over a lossy loopback Transport; fuzzing of the Input Batch and message-protocol parsers.
- Platform Layer Cases for lifecycle ordering, including the final `Suspending` Frame, Storage completion, the zero-size Surface and Frames withheld while suspended; a callback-driven stub layer in the out-of-tree sample; a fake-adapter Case with ASTC and no BC for Requirement merging; a networking Case with a suspend longer than the timeout; an audio pause-all Case; a Fixed Update catch-up cap invariant.

**Prior art in the repo.** None yet in code, because nothing is built; the design precedent is ADR 0020 and ADR 0027. The engine owns a small reflection-free Case model (a name, capability tags and a delegate, a generated registry, a minimal runner reporting NDJSON, a converter to TRX or JUnit XML, a generated adapter for the standard framework on CoreCLR), with its own assertion API, used by every SPI suite and every suite that runs on AOT or WASM; CI checks the expected Case count. CoreCLR-only suites use MSTest 4.4 on Microsoft.Testing.Platform.

**Where the tests run.** The headless engine suites run on CoreCLR JIT, a NativeAOT executable and Mono WASM, which makes them the AOT and trim proof, using Recorded Oracle Outputs so no native Oracle is needed there. The Shader Compiler, live Oracle runs and the bake are CoreCLR-only. The browser Backend, browser Platform Layer and worker protocol run in headless Chromium. The Merge Gate runs on hosted x64 Windows and Linux plus arm64 Linux; nightly adds fresh seeds, the drift check on Recorded Oracle Outputs, CoreCLR-WASM smoke and wall-clock benchmarks; the self-hosted Hardware Lane runs real-GPU suites and must be green on the exact release commit. macOS has an evidence-only Mac Lane when it is built, never a gate.

## Out of Scope

- A visual editor; the workflow is code-only.
- Building or testing macOS and Metal, iOS, Android and consoles in V1. They are designed for (ADRs 0032 and 0033) and nothing for them is built, tested or gated; console vendor SDK specifics are unavailable to the project.
- Safari and iOS browsers; mobile browsers beyond best-effort Chrome on Android. Firefox only as a conditional target that is dropped if the worker-hosted design does not work there.
- A WebGL, GL, GLES or WebGPU compat-mode Backend or any second, lower baseline.
- Renderer features beyond V1 (deferred and clustered shading, GI, SSAO, bloom, decals, LOD, a render graph), particle features beyond V1 (sub-emitters, ribbons, mesh and soft particles), GUI features beyond V1 (grid layout, world-space panels, assistive-technology bridges), text features beyond V1 (variable fonts, hinting, custom shapers), animation features beyond V1 (retargeting, state machines, 2D skeletal, full-body IK), audio features beyond V1 (DSP chains, HRTF, voice chat, Opus and MP3), physics beyond V1 (ragdolls, vehicles, soft bodies, terrain), and rollback or lockstep networking and browser unreliable transport.
- Automatic asset eviction, patching, DLC and mod loading, cross-version loading of Content Packs and network peers, package signing and SBOMs, long-term support lines.
- Internals that ADRs defer to the time the relevant package is planned: Shader Compiler internals and the DXIL lowering, text package internals, protocol opcode tables and byte layouts, Oracle manifest and recording formats, the Build lane names, release lane internals, Metal Backend internals, and mobile and console internals. They are listed in the map's Not yet specified section and are specified when the work is planned, not decided here.
- Engine code itself: the spec is the architecture to build from; this effort produced decisions, not implementation.

## Further Notes

- **Sources of truth.** The glossary defines every term used here; ADRs 0001 to 0033 record the decisions; the effort's map indexes the 45 resolved decision tickets and lists everything deferred. Research facts behind the decisions are on the `research/*` branches named in the tickets and are not part of this spec.
- **Known risks to plan around.** (1) The managed DXIL backend's lowering to `dx.op` was not proven by the spike (about 6 to 10 kLOC remain) and gates D3D12 as the Windows default; the dxc byte diffs must stay as the Oracle. (2) Official NativeAOT for browser WASM is not in .NET 11, so the browser runs on Mono with NativeAOT-compatibility enforced by desktop CI. (3) Worker-hosted browser verification is Chromium-only. (4) Unmeasured: the on-device MSL compile cost, the Android Baseline fraction, and mobile memory budgets.
- **Dependencies between packages** are fixed by the allow-list in ADR 0029; build planning should start from the dependency order it implies (core and ECS, the Platform Layer SPI with the headless layer and the Case model first, then the RHI with the null Backend, then real Backends and the Shader Compiler, then the optional packages). That ordering is a planning decision for the next phase, not recorded as an ADR.
- **Triage.** This spec could not be given the `ready-for-agent` triage tag: the tasklog triage action applies to tickets only, not to a spec item. Build tickets created from it should be triaged individually.
- **Branches and commits.** The decision work is committed on `main`; the spec text lives in the effort's spec item and is not yet committed.
