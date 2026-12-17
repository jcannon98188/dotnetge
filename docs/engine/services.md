# Core services

A **Service** is a Game-wide facility reached through `Game.Services` (`Add<T>`, `Get<T>`, `TryGet<T>`) and shared by every World. `Core` registers the Time Service and the Platform Service; the optional packages bring their own and a game adds them. A Service marked `[Service]` is a parameter a `[System]` method can take as `in S` or `ref S` (see [The ECS](ecs.md#services-resources-and-events)); the engine's own System factories are still hand-written `SystemDescriptor`s that close over theirs.

The packages on this page are all optional except Assets and Input, which live in `Core`. Each package's own `README.md` is the detailed record of what is implemented.

## Assets and Content Packs

[ADR 0017](../adr/0017-assets-are-path-identified-baked-per-target-profile-and-loaded-by-a-budgeted-async-pipeline.md) and [ADR 0023](../adr/0023-content-is-authored-as-one-text-syntax-or-interchange-formats-and-baked-into-descriptor-keyed-scenes-and-plain-asset-data.md).

- An **Asset** is identified by its normalised path (plus an optional `#fragment`); its `AssetId` is a 64-bit FNV-1a hash of that path. Components and Scenes refer to Assets with `AssetRef<T>` (and `AssetSetRef` for a group), which are plain blittable values.
- Assets are baked at build time into **Content Packs** per target profile, and read through an `IContentArea`, a read-only, asynchronous store with no file paths. `HeadlessPlatformLayer` offers `MemoryContentArea` and `DirectoryContentArea`; the desktop layer exposes its own.
- `AssetService` (reached as `Game.Assets`) loads and unloads Assets and Asset Sets by request count, inside a per-pump byte and upload budget (`GameOptions.AssetBudget`), and never evicts on its own, not even on a Memory Warning. `Game.Frame` calls `Assets.Pump()` once per Frame, before any System runs.
- A runtime loader per kind (`AssetLoader<T>`) turns the baked bytes into the usable value. Kinds that ship include scenes, textures, meshes and materials, sprites and atlases, tile maps, fonts, string tables, audio clips, streams and mixers, skeletons and animation clips.
- `GameOptions.ExpectedContentBuildId` ties the code to the content: a Content Pack baked for another build is refused.
- The baker is a build-time tool (`tools/Content.Build`, with importers in `tools/Content.Importers` and processors in `tools/Content.Processors`): `ContentBaker.Bake` takes a Target Profile and the sources and returns the manifest and the Content Packs. Its README says the MSBuild task and plugin host that wrap it are separate work. The dev launcher bakes again and reloads changed Assets without a restart ([ADR 0004](../adr/0004-hot-reload-is-whole-module-reload-with-snapshot-restore.md)).

Scenes are Assets too (see [The ECS](ecs.md#scenes)). Content tooling that exists today covers the formats above; the compressed texture targets ASTC and ETC2 are deferred.

## Input and Actions

[ADR 0031](../adr/0031-input-is-routed-in-an-input-phase-split-into-per-tick-snapshots-and-read-as-generated-actions.md) and [ADR 0033](../adr/0033-mobile-and-console-are-designed-for-through-an-append-only-lifecycle-and-surface-contract-with-no-mobile-code-in-v1.md). The **Input Service** (`Game.Input`) runs in the Input Phase before any System.

1. The Platform Layer supplies an **Input Batch** per Frame: timestamped key, mouse, touch, pen, gamepad and text events.
2. The service splits it into one **Input Snapshot** per Fixed Update, so a Frame that owes three Fixed Updates presents three consistent Snapshots, and a Frame with none presents none.
3. **Bindings** map device inputs to **Actions**, grouped into **Action Maps**. Actions are declared in C# and the generator makes typed handles and `GeneratedActions.All`:

```csharp
[ActionMap("Play")]
[Axis1DAction("Move")]
[ButtonAction("Jump")]
[ButtonAction("Restart")]
public static partial class Play
{
}
```

This is the declaration from `samples/CrateDash/CrateDash.Game/Components.cs`. The generator fills the class in with one typed handle per Action (`Play.Move`, `Play.Jump`, `Play.Restart`) and lists the map in `GeneratedActions.All`.

4. A System reads the typed Action State (a Resource of its World, taken as `in ActionStates`, and part of every Snapshot), which is one value per Fixed Update: a button press is true for exactly one Fixed Update, not for the next Frame.

Default Bindings are a JSON document, and a Local Player can rebind at run time. Crate Dash's defaults (`CrateDashBindings.Defaults`) bind the Move axis to A and D, the left and right arrows and the left gamepad stick with a dead zone, and register them with `Game.Input.Register(world, GeneratedActions.All, BindingSet.Parse(...))`. The Input Service also recognises Gestures from touch input.

`ActionStates.Inject` is the remote-input path: a Server writes a Client's input into Action State for the Input Components it replicates. A GUI or Debug UI router that consumes an event removes it before the Game sees it.

Gaps: the desktop Platform Layer does not yet produce touch, pen or gamepad events, although the Input Service handles them and the headless layer can script them.

## Audio

[ADR 0025](../adr/0025-audio-is-an-optional-package-that-resolves-every-voice-game-side-and-drives-thin-audio-backends.md) and [ADR 0033](../adr/0033-mobile-and-console-are-designed-for-through-an-append-only-lifecycle-and-surface-contract-with-no-mobile-code-in-v1.md). `DotNetGE.Audio`:

- `AudioService` resolves every **Voice** on the Game side: pitch, gain, spatial panning for mono, stereo, 5.1 and 7.1, optional Doppler, Voice stealing, and pause-all in the final `Suspending` Frame. It mixes through **Buses** defined by a **Mixer** Asset. The Game calls `AudioService.Update(game)` once per Frame.
- An **Audio Backend** is thin: it only plays the mixed result. The ones that exist are Null, Offline (renders to memory, for Cases), Software (over an `IAudioSink` supplied by a Platform Layer) and WebAudio (in `Audio.Browser`). `AudioBackends.ForPlatform(layer)` picks the one that fits.
- Assets: `AudioClip` (decoded PCM, from a managed WAV decoder), and compressed clips and **Audio Streams** from managed FLAC and Ogg Vorbis decoders. Cues can also be built in code: Crate Dash makes its sound effects with `new AudioClip(short[] samples, channels, rate)` and plays them with `AudioService.Play(clip)`.
- `Audio Source` and `Audio Listener` Components carry their own positions, because the Transform family is not wired into audio yet. The service lists its events in `AudioService.Events`.

Gaps: `DotNetGE.Conformance.Audio` is a skeleton, and the WebAudio Backend plays decoded clips but not streams.

## Text

[ADR 0015](../adr/0015-text-is-our-own-managed-stack-with-full-script-shaping-and-on-demand-glyph-atlases.md), [ADR 0024](../adr/0024-text-assets-are-font-families-and-stacks-per-locale-string-tables-and-plain-data-spans.md) and [ADR 0026](../adr/0026-the-gui-text-input-commits-each-edit-as-a-new-stored-value-and-keeps-composition-and-undo-in-a-gui-service.md). `DotNetGE.Text` is a managed text stack:

- Unicode segmentation (grapheme, word, line) and the bidirectional algorithm, generated from pinned UCD data.
- An OpenType font parser (TrueType and CFF outlines, GSUB, GPOS) and a shaper that follows HarfBuzz 15.2.0, with script engines for Latin and related scripts, Hebrew, Arabic and Syriac, and Thai and Lao. Indic, Khmer, Myanmar, Hangul and the Universal Shaping Engine scripts are not implemented, and a run in one of them is refused.
- A rasteriser that follows FreeType's anti-aliased scan converter and an MTSDF generator, feeding on-demand **Glyph Atlases**.
- Text Assets and localisation: **Font Families** and **Font Stacks**, **String Tables** with a MessageFormat 2 subset and CLDR plural and number rules, and a `LocaleService`.
- A text edit model (caret, selection, grapheme-aware delete) used by the GUI.

Text in a Component is a `TextHandle` into the World's Text Store (see [The ECS](ecs.md#text-store)). The Renderer draws text from Glyph Atlases through `Gui.Renderer`.

Gaps: glyph runs are not reordered for right-to-left and bidirectional layout (the direction only mirrors alignment), layout does not resolve fallback through Font Stacks, underline and strikethrough are carried but not drawn, and the GUI has no editable text field yet although the edit model exists.

## Net

[ADR 0005](../adr/0005-networking-is-server-authoritative-replication-in-an-optional-package.md). `DotNetGE.Net` is server-authoritative replication.

- A **Transport** (`ITransport`) is a packet pipe with three Channels: UnreliableSequenced, ReliableOrdered and ReliableUnordered. Transports are Loopback (in-process, over virtual time, with seeded loss and jitter, used by Cases and for local sessions), UDP (a thin reliability layer of the engine's own over one socket) and WebSocket (every Channel mapped onto one reliable stream; the browser uses this). `NetTransports.Supported` lists what the platform offers, and `NetTransports.Create(kind)` builds one.
- `NetworkServer` and `NetworkClient` attach to a Game and bring their own Systems: the Server receives in the Input Phase and sends in the Update Phase. A Client joins with a handshake carrying the protocol version, the content build id and a hash of the replicated schema, so mismatched builds refuse each other.
- `[Replicated]` Components are the replicated state. The Server gives each such Entity a **Network Id** that is never reused, and the Client creates and destroys its own Entities to match. `NetworkServer.RelevanceFilter` decides what each Client sees.
- `[NetMessage]` structs are plain data sent either way with `Send` and `Broadcast`, and received with `TakeMessages<T>`.
- **Prediction**: a game lists its input Components and a **Prediction Set**; the Client runs the set on its `Predicted` Entities each Fixed Update, then re-runs it from the Server's corrected state over a rewind ring ([ADR 0013](../adr/0013-change-versions-and-re-runnable-system-sets.md)). Physics steps are System Sets that declare their writes, so they rewind.
- **Lag compensation**: `NetworkServerOptions.LagCompensationTicks` keeps recent replicated state so a hit check can ask where an Entity was when the shooter fired.

Crate Dash uses all of it: `Hero` and `Visual` are `[Replicated]`, `DriveRequest` is a `[NetMessage]`, and the sample's Server (`samples/CrateDash/CrateDash.Server`) runs the same Game headless over UDP or WebSocket.

Gaps: other Clients' Entities are not interpolated (they snap to each received state), fields are not quantised or compressed, and the listening WebSocket Transport has no TLS.

## Physics

[ADR 0019](../adr/0019-physics-is-our-own-managed-engine-over-ecs-components-in-two-optional-packages.md). The physics engines are managed and our own, in two packages over `Physics.Common`.

| | `DotNetGE.Physics2D` | `DotNetGE.Physics3D` |
| --- | --- | --- |
| Parity target | A port of Box2D v3.1.1 (soft-step solver, sensors, six joint kinds, queries, character mover) | Jolt's constants and step order (sequential impulses, speculative and continuous contacts, six joint kinds, sensors) |
| Components | `Pose2D`, `Body2D`, `Collider2D`, `Joint2D`, and one `PhysicsSettings2D` | `Pose3D`, `Body3D`, `Collider3D`, `Joint3D`, and one `PhysicsSettings3D` |
| Step | Exclusive System `PhysicsSystems2D.Step`, System Set `Physics2D.Step` (`PhysicsSystemSets.Step2D`) | `PhysicsSystems3D.Step`, System Set `Physics3D.Step` |
| Contact events | `PhysicsQueries2D.ContactEvents(world)` | `PhysicsQueries3D.ContactEvents(world)` |
| Verified against | Recorded Box2D outputs, bit for bit | Recorded Jolt outputs |

A step is an Exclusive System that declares writes to its pose and body Components, so a Prediction re-run rewinds it. The **Physics Scene** is derived, per World, and rebuilt after a Snapshot restore, a Reload or a re-run; it is never stored. The 2D contact solver has a scalar path and a four-lane `Vector128` path that give identical bits.

Crate Dash's rules show the wiring: gameplay `Drive` is `[Before(PhysicsSystemSets.Step2D)]`, a hand-written `Physics` System runs `PhysicsSystems2D.Step.Run(world, null)` in that Set, and `Collect` runs `[After(PhysicsSystemSets.Step2D)]`, reading `ContactEvents`.

Gaps: physics writes `Pose2D` and `Pose3D`, not the Transform family; there is no Events facility, so contact events are read by a query; a dynamic Body with a parent is not rejected because no parent link is consulted. In 3D, joint springs, position-mode motors and twist limits are not implemented, and continuous collision does not cover dynamic against dynamic.

## Animation

[ADR 0028](../adr/0028-animation-is-cosmetic-and-evaluated-into-a-derived-pose-in-an-optional-package.md). `DotNetGE.Animation` is cosmetic and evaluated each Frame into a derived pose (it never references a Renderer).

- Sprite animation: the `SpriteClip` Asset, the `SpriteAnimator` Component and `AnimationSystems.Create` in the Update Phase, which writes the current `Sprite`. Clip markers raise Animation Events (`AnimationEvents.Of(world)`).
- Skeletal animation: `Skeleton` and `AnimationClip` Assets, the `Animator` Component (four blended slots, crossfades, pose layers, joint masks), the derived `SkeletonPose` cache, sockets and three IK solvers.
- The result is published as Skin Palettes to the contract in `Graphics`, which the 3D Renderer reads.

Not built: state graphs, a glTF skin and animation importer, skeletal Animation Events, root motion, and Aseprite import.

## GUI

[ADR 0012](../adr/0012-the-gui-is-an-ecs-native-retained-layer-with-a-separate-immediate-mode-debug-ui.md), [ADR 0026](../adr/0026-the-gui-text-input-commits-each-edit-as-a-new-stored-value-and-keeps-composition-and-undo-in-a-gui-service.md) and [ADR 0031](../adr/0031-input-is-routed-in-an-input-phase-split-into-per-tick-snapshots-and-read-as-generated-actions.md).

- **`DotNetGE.Gui`** is the retained GUI: a node is an Entity with small unmanaged Components (`GuiNode`, `GuiBox`, `GuiLook`, `GuiValue`, `GuiText` and others), built with `GuiNodes`. A flexbox layout engine follows CSS Flexbox Level 1. Hover, Focus and press Capture are Components, so a GUI survives a Snapshot restore and replays deterministically. `GuiRouter` is the Input Router: it marks the events it handles consumed so the Game's Systems see only what is left, and Focus moves with Tab, the arrow keys and the directional pad. Tweens animate opacity, offset and scale.
- `GuiService` is the Game-facing service: `Systems()` returns the tween and layout Systems, `Attach(game)` hooks its router into the Input Service, `Themes` holds the Themes and `Events` the GUI Events of the Frame. Crate Dash builds its HUD with `GuiNodes.CreateRoot` and `Create` (a Button role and a ProgressBar role) and reads `GuiEventKind.Clicked`.
- **`DotNetGE.Gui.Renderer`** draws the tree, and any `IGuiCommandSource`, through the Graphics Service.
- **`DotNetGE.DebugUi`** is a separate immediate-mode service for developer panels (`Label`, `Section`, `Button`, `Graph`). Its source is wrapped in `#if DOTNETGE_DEBUGUI`, which every configuration but Release defines, so a Release build contains none of it.

Gaps: Themes and Styles are code, not Assets; there is no editable text field in the retained GUI yet.

## Particles

[ADR 0014](../adr/0014-particles-are-cosmetic-gpu-simulated-and-owned-by-an-optional-package.md). `DotNetGE.Particles` is cosmetic and GPU-simulated.

- An **Emitter Definition** (spawn rate, bursts, lifetime, shape, space, acceleration, drag, turbulence, up to two plane colliders, size and colour over life as curves) is registered with `EmitterRegistry` and checked at registration; an `Emitter` Component names it.
- A Particle is never an Entity. Play state, timing and spawn counts are computed on the CPU from the Definition alone, and the GPU is never read back in a running Game.
- One GPU pool of 64-slot blocks backs all Emitters. `ParticleSystems.Create` gives an exclusive Update System (slices and playback) and an exclusive Render System (one compute dispatch, then one instanced draw per Emitter for every camera). An Emitter that cannot get a slice does not spawn and a development-only warning is raised.
- Particles are not in a Snapshot. Test-only readback exists where `DOTNETGE_PARTICLE_READBACK` is defined, which is every configuration but Release.
