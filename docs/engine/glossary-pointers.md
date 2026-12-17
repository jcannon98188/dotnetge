# Glossary pointers

[GLOSSARY.md](../../GLOSSARY.md) at the repository root is the one place terms are defined, and these pages use its terms exactly. This page says which section of it to read for each part of the engine, which ADRs govern that part, and which page of this documentation covers the code.

| Glossary section | Terms it defines (examples) | ADRs | Covered in |
| --- | --- | --- | --- |
| Hosting and the frame | Game, Platform Layer, Frame, Frame Request, Input Batch, Fixed Update, Variable Update, Interpolation Alpha, Launcher, Surface, Platform Command, Storage Area, Shim, Worker Host, Boot Manifest | [ADR 0001](../adr/0001-tick-driven-systems-first-game-host.md), [ADR 0016](../adr/0016-platform-layer-is-data-in-per-frame-and-recorded-commands-out.md), [ADR 0033](../adr/0033-mobile-and-console-are-designed-for-through-an-append-only-lifecycle-and-surface-contract-with-no-mobile-code-in-v1.md) | [Architecture](architecture.md), [Platform layers](platform-layers.md) |
| Worlds and systems | World, Entity, Component, Tag, System, Query, Phase, System Set, Command Buffer, Exclusive System, Change Version, Scene, Service, Resource, Event | [ADR 0002](../adr/0002-unmanaged-components-in-archetype-chunks.md), [ADR 0003](../adr/0003-generated-systems-with-declared-access-and-serial-equivalent-execution.md), [ADR 0013](../adr/0013-change-versions-and-re-runnable-system-sets.md), [ADR 0018](../adr/0018-managed-data-lives-in-a-world-owned-store-of-immutable-values-freed-by-reachability.md), [ADR 0034](../adr/0034-systems-take-services-resources-and-events-by-injection-with-declared-access-and-events-are-dropped-at-the-end-of-the-next-frame.md) | [The ECS](ecs.md) |
| Reloading | Game Module, Reload, Snapshot | [ADR 0004](../adr/0004-hot-reload-is-whole-module-reload-with-snapshot-restore.md) | [Platform layers](platform-layers.md#the-launcher), [The ECS](ecs.md#snapshots) |
| Rendering | RHI, Backend, Command Encoder, Command Stream, Completion Record, Baseline, Feature, Requirement, Shader, Shader Compiler, Shader Variant, Reason Code, Start-up Failure, Graphics Service | [ADR 0008](../adr/0008-rhi-shaped-like-webgpu-over-our-own-backends.md), [ADR 0009](../adr/0009-shaders-are-wgsl-compiled-by-our-own-managed-compiler.md), [ADR 0022](../adr/0022-requirements-are-assembly-attributes-merged-by-one-generator-and-checked-at-build-time-and-start-up.md) | [Rendering](rendering.md) |
| Spatial content and Renderers | Renderer, Camera, Transform, Render Layer | [ADR 0010](../adr/0010-rendering-is-a-shared-foundation-with-separate-2d-and-3d-renderers.md), [ADR 0011](../adr/0011-one-3d-capable-transform-family-serves-2d-and-3d.md) | [Rendering](rendering.md#renderers), [The ECS](ecs.md#the-transform-family) |
| Particles | Emitter, Emitter Definition | [ADR 0014](../adr/0014-particles-are-cosmetic-gpu-simulated-and-owned-by-an-optional-package.md) | [Core services](services.md#particles) |
| Audio | Audio Service, Voice, Bus, Mixer, Audio Backend, Audio Lock | [ADR 0025](../adr/0025-audio-is-an-optional-package-that-resolves-every-voice-game-side-and-drives-thin-audio-backends.md) | [Core services](services.md#audio) |
| Animation | Sprite Clip, Animator, Skeleton, Skin Palette, Pose | [ADR 0028](../adr/0028-animation-is-cosmetic-and-evaluated-into-a-derived-pose-in-an-optional-package.md) | [Core services](services.md#animation) |
| Input | Action, Action Map, Action State, Binding, Input Snapshot, Local Player, Gesture | [ADR 0031](../adr/0031-input-is-routed-in-an-input-phase-split-into-per-tick-snapshots-and-read-as-generated-actions.md) | [Core services](services.md#input-and-actions) |
| In-game GUI | GUI, GUI Root, Theme, Focus, GUI Renderer, Tween, Debug UI | [ADR 0012](../adr/0012-the-gui-is-an-ecs-native-retained-layer-with-a-separate-immediate-mode-debug-ui.md), [ADR 0026](../adr/0026-the-gui-text-input-commits-each-edit-as-a-new-stored-value-and-keeps-composition-and-undo-in-a-gui-service.md) | [Core services](services.md#gui) |
| Text | Font Family, Font Stack, Glyph Atlas, String Table, Locale, Text Store, Text Handle | [ADR 0015](../adr/0015-text-is-our-own-managed-stack-with-full-script-shaping-and-on-demand-glyph-atlases.md), [ADR 0024](../adr/0024-text-assets-are-font-families-and-stacks-per-locale-string-tables-and-plain-data-spans.md) | [Core services](services.md#text) |
| Assets and content | Asset, Asset Id, Asset Reference, Asset Set, Scene Instance, Content Pack, Content Area, Target Profile, Build Id | [ADR 0017](../adr/0017-assets-are-path-identified-baked-per-target-profile-and-loaded-by-a-budgeted-async-pipeline.md), [ADR 0023](../adr/0023-content-is-authored-as-one-text-syntax-or-interchange-formats-and-baked-into-descriptor-keyed-scenes-and-plain-asset-data.md) | [Core services](services.md#assets-and-content-packs), [The ECS](ecs.md#scenes) |
| Networking | Server, Client, Transport, Channel, Network Id, Replication, Prediction, Prediction Set | [ADR 0005](../adr/0005-networking-is-server-authoritative-replication-in-an-optional-package.md) | [Core services](services.md#net) |
| Physics | Body, Collider, Sensor, Physics Scene, Physics Query, Contact Event | [ADR 0019](../adr/0019-physics-is-our-own-managed-engine-over-ecs-components-in-two-optional-packages.md) | [Core services](services.md#physics) |
| Testing | Case, Oracle, Recorded Oracle Output, Conformance Suite, Recording, Equivalence Harness, Merge Gate, Hardware Lane | [ADR 0020](../adr/0020-testing-is-oracle-first-with-native-oracles-confined-to-ci-and-dev.md), [ADR 0027](../adr/0027-ci-gates-merges-on-hosted-runners-and-reserves-hardware-and-wall-clock-for-nightly-and-release.md) | [Build and test](build-and-test.md) |
| Repository layout | Dependency Allow-list, Browser Family, Build SDK | [ADR 0029](../adr/0029-one-repo-one-solution-with-explicit-package-boundaries-and-an-allow-listed-dependency-graph.md) | [Architecture](architecture.md#dependency-rules) |
| Versioning and stability | Engine Version, Stable API, Unstable API, Change Fragment | [ADR 0030](../adr/0030-all-packages-version-in-lockstep-with-stable-and-unstable-api-tiers.md) | [Build and test](build-and-test.md#versioning-and-the-release-pipeline) |

Browser and platform decisions that cut across sections: [ADR 0006](../adr/0006-browser-v1-runs-on-mono-aot-with-the-game-hosted-in-a-worker.md) and [ADR 0021](../adr/0021-the-browser-layer-speaks-a-binary-message-protocol-and-replays-a-packed-command-stream.md) (the browser), [ADR 0007](../adr/0007-sdl3-on-desktop-own-browser-layer-and-own-generated-bindings.md) (desktop), and the designed-for but unbuilt [ADR 0032](../adr/0032-macos-and-metal-are-designed-for-as-an-apple-silicon-backend-with-text-msl-and-an-evidence-only-mac-lane.md) (macOS and Metal).

## Words the glossary asks us not to use

The glossary lists, for each term, words to avoid because they mean something else or blur two terms. These pages follow that. The ones most likely to slip in:

| Say | Not |
| --- | --- |
| Fixed Update | tick, as a name for the step (the ADR file names and some API identifiers still say tick) |
| Variable Update, or the Update Phase | a bare "update" |
| Platform Layer | host, in the sense of the thing that runs a Game (a Case suite's host is a different thing: the CoreCLR, NativeAOT or WASM program that runs Cases) |
| Surface | window or canvas, for what a Game draws to |
| Audio Backend | backend, alone, for audio (a Backend is an RHI Backend) |
| Game Module | game assembly |
| Scene | prefab, level |
| System | script, manager |
| Service | singleton |
| Case | test method, fact |
| Golden | not an Oracle (a golden is a stored expected output) |

When a term here and a term in `GLOSSARY.md` disagree, the glossary wins and the page is wrong.
