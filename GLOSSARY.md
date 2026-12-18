# DotNetGE

A code-centric, ECS-style game engine for .NET, aimed at 2D and 3D games that run on desktop and in the browser.

## Language

### Hosting and the frame

**Game**:
The object a game author creates to host their game; it owns the Worlds and is advanced one Frame at a time.
_Avoid_: App, engine instance

**Platform Layer**:
The per-environment layer (desktop OS, browser) that creates the window and surface and asks the Game to run each Frame.
_Avoid_: Host, backend (backend means a graphics API)

**Surface**:
The thing the renderer draws into, described to it by the Platform Layer with its size, display scale and orientation; the renderer never sees the windowing library behind it.
_Avoid_: Window (a window is one way to get a Surface), canvas, swap chain

**Input Batch**:
The platform-neutral, ordered list of input and lifecycle events a Platform Layer gathers since the last Frame and delivers to the Game together.
_Avoid_: Input queue, event stream

**Frame Request**:
What a Platform Layer hands the Game with each Frame: a timestamp from the layer's own clock, the current Surface description and the lifecycle state; together with the Input Batch it is everything the platform tells the Game.
_Avoid_: Tick, update call

**Platform Command**:
A recorded request from the Game to the Platform Layer (cursor, clipboard, fullscreen, text-input state, rumble, quit) that the layer applies after the Frame; anything that needs an answer gets it back as an event.
_Avoid_: Platform call, signal (Command Buffer and Command Encoder are different things)

**Platform Info**:
The static description of a Platform Layer the Game reads at start-up: its name and kind and what the platform can do, such as quit, fullscreen, pointer lock, touch or rumble.
_Avoid_: Capabilities, platform detection

**Storage Area**:
One of the two named places a Platform Layer offers for a game's own data, user data (saves and settings) and cache, read and written asynchronously without file paths.
_Avoid_: Save folder, file system, persistent data path

**Suspending**:
The lifecycle event a Platform Layer delivers in one final Frame before the OS may freeze or end the process, giving the Game its chance to save; the layer then withholds Frames until the Game is resumed.
_Avoid_: Pause, background event, shutdown

**Memory Warning**:
The lifecycle event that reports the operating system is short of memory; the engine answers by releasing only what it can re-create, and the Game decides what else to unload.
_Avoid_: Low-memory callback, eviction

**Thermal State**:
The platform-reported level of device heat (four levels) that a Platform Layer passes to the Game, which alone decides whether to reduce its work.
_Avoid_: Throttle event, temperature

**Shim**:
The main-thread half of the browser Platform Layer: it owns the page's canvas and every DOM-only input and device, and starts and talks to the Worker Host.
_Avoid_: Wrapper, bridge, main host

**Worker Host**:
The half of the browser Platform Layer that runs the Game, the Frame loop and WebGPU rendering in a Web Worker, or on the main thread in the same-thread placement.
_Avoid_: Game worker, runtime host

**Launcher**:
The thin per-platform project that links one Platform Layer and the Backends the platform needs, adds platform-specific Requirements and start-up settings, and starts the Game; the game's own code lives in a shared library that every Launcher uses.
_Avoid_: Host, entry project, bootstrapper

**Start-up Failure**:
The Game not starting because the platform or GPU cannot meet what the Game needs (no graphics API, no suitable adapter, a missing required Feature, a Limit that is too low, a version mismatch), reported with a Reason Code; it happens before the first Frame, so no Game code has run.
_Avoid_: Init error, crash

**Reason Code**:
The short named cause of a Start-up Failure or of a lost device, with structured detail such as the Feature or Limit involved and its required and actual values, shown by each Platform Layer in its own way and passed to the Game's error handler.
_Avoid_: Error code, exit code

**Boot Manifest**:
The browser build's baked list of the Features and Limits the Worker Host must request from the adapter before the Game's runtime loads, generated from the same merged Requirements as every other platform.
_Avoid_: Config file, feature list

**Frame**:
One pass of the Game's work, requested by the Platform Layer: input routing, then zero or more Fixed Updates, then one Variable Update, then rendering.
_Avoid_: Tick, cycle

**Fixed Update**:
A simulation step of constant duration; zero or more run per Frame so that simulation is independent of display rate.
_Avoid_: Physics tick, fixed tick

**Variable Update**:
The once-per-Frame step that runs after the Fixed Updates and sees real elapsed time.
_Avoid_: Update (ambiguous between the two kinds)

**Interpolation Alpha**:
How far the current Frame sits between the last two Fixed Updates, used to smooth what is rendered.
_Avoid_: Lerp factor, partial tick

### Worlds and systems

**Entity**:
An identity within a World to which Components attach.
_Avoid_: Game object, actor, node

**Component**:
A piece of data attached to an Entity that describes one aspect of it.
_Avoid_: Property, behaviour, script

**Tag**:
A Component with no data, used only to mark Entities.
_Avoid_: Flag, marker

**World**:
A self-contained set of entities and the Systems that act on them, with its own schedule; a Game has a default World and may host more.
_Avoid_: Level, scene (a Scene is something spawned into a World, not a container)

**Scene**:
A stored, reusable set of Entities and their Components that can be spawned into a World; Scenes can contain other Scenes, and there is no separate prefab concept. The engine has no runtime Scene object: loading a level means spawning a Scene into a World.
_Avoid_: Prefab, level, map

**System**:
A unit of game behaviour registered in a World and run in a Phase; gameplay logic lives in Systems, not in Game overrides.
_Avoid_: Script, manager, behaviour

**Query**:
A System's declaration of which Entities it works on, by the Components they have or lack.
_Avoid_: Filter, view, group

**Command Buffer**:
A recorded list of Entity creations, destructions and Component changes requested by a System, applied by the World at a safe point rather than immediately.
_Avoid_: Deferred call, queue

**Change Version**:
A World-wide counter value stamped on a Component column of a chunk when a System that may write it runs, so code can ask what changed since an earlier version.
_Avoid_: Timestamp, dirty flag

**Exclusive System**:
A System that declares whole-World access and so runs alone, never alongside other Systems.
_Avoid_: Main-thread system

**Phase**:
A named stage of the Frame in which Systems run: Startup, Input, FixedUpdate, Update, Render or Shutdown. Input runs once per Frame, before the Fixed Updates.
_Avoid_: Stage, step (step means a Fixed Update)

**System Set**:
A named group of Systems that ordering rules can refer to as one.
_Avoid_: Group, category

**Event**:
A typed message that one System sends and other Systems in the same World receive, for something that happened rather than state that persists.
_Avoid_: Signal, callback, notification

**Service**:
An engine facility such as time, input, graphics or assets, owned by the Game and shared by every World, which a System receives by injection rather than by static access.
_Avoid_: Singleton, manager, global

**Resource**:
A single value of a game-defined type that a World owns and its Systems share: per-World game state that belongs to no Entity.
_Avoid_: Singleton, global, singleton component

### Reloading

**Game Module**:
The game author's own code and types (Components, Systems, Resources, Events) as one replaceable unit, distinct from the engine and the Game that hosts it.
_Avoid_: Game assembly (an implementation detail), plugin, mod

**Reload**:
Replacing a running Game's Game Module with a newly built one during development while keeping the state of its Worlds.
_Avoid_: Hot swap, live patch, edit-and-continue

**Snapshot**:
A byte-for-byte capture of the state of every World, independent of the Game Module that produced it, from which Worlds can be rebuilt.
_Avoid_: Save, dump, checkpoint

### Rendering

**RHI**:
The one graphics interface that rendering code is written against, shaped like WebGPU, with a Backend behind it for each graphics API. Short for render hardware interface.
_Avoid_: Graphics layer, renderer (the renderer is built on top of it)

**Backend**:
The RHI's implementation for one graphics API (Vulkan, D3D12, WebGPU) or for none (the null Backend, which accepts every call and draws nothing).
_Avoid_: Driver, renderer, Platform Layer

**Metal Backend**:
The Backend for Apple's Metal API on Apple-silicon Macs; designed for and recorded, but neither built nor tested in V1.
_Avoid_: macOS renderer, MoltenVK path

**Graphics Service**:
The Service through which Systems reach the RHI: it owns the one GPU device and the presentation target for the Surface, hands out the current frame's backbuffer and Command Encoders, and paces the CPU against the GPU.
_Avoid_: Renderer, graphics manager, GraphicsDevice

**Command Encoder**:
A single-use recording object a System fills with GPU work, which the Graphics Service submits in System order at the end of the Render Phase.
_Avoid_: Command Buffer (that means the recorded list of Entity changes), command list

**Command Stream**:
The packed record of one Frame's RHI work that the browser Backend hands to the browser's WebGPU to replay; the null Backend records the same form for tests.
_Avoid_: Command Buffer (that means the recorded list of Entity changes), Command Encoder (one of the recorders it is built from), draw list

**Completion Record**:
An answer the GPU or browser gives later (readback finished, a pipeline ready, a Frame's work done, an error or device loss), read by the Backend at the start of the next Frame.
_Avoid_: Callback, promise, fence

**Baseline**:
The limits and texture formats that every Backend guarantees, equal to WebGPU's defaults, so engine and game code can rely on them without checking.
_Avoid_: Minimum spec, lowest common denominator

**Feature**:
A capability above the Baseline, such as bindless access, mesh shaders or ray tracing, that a Backend advertises and code queries at runtime before using.
_Avoid_: Extension, capability flag

**Requirement**:
A Feature (required or optional) or a minimum Limit above the Baseline that a Renderer, Shader or Game declares it needs; checked at build time where it can be and at start-up against the actual GPU. Requirements from every linked package, the Game and the Launcher are merged into one set; a required one that is not met causes a Start-up Failure.
_Avoid_: Dependency, capability check

**Feature Set**:
The immutable list of Features a Device was created with (every required Feature and the optional ones the adapter had), fixed at start-up and queried by code and by the Shader Variant selector.
_Avoid_: Capabilities, device caps

**Shader**:
A GPU program written in WGSL, with imports and variant toggles, that the Shader Compiler turns into Shader Modules; engine and game authors write Shaders the same way.
_Avoid_: Effect, material (a material is a use of a Shader), HLSL or GLSL source

**Shader Module**:
The compiled form of one Shader Variant for one Backend: a blob tagged with its format (SPIR-V, DXIL, WGSL, or MSL source text for the Metal Backend), which the RHI accepts but never compiles itself.
_Avoid_: Shader binary, bytecode

**Shader Compiler**:
The engine's own managed compiler that turns Shaders into Shader Modules for every Backend, and reports each Shader's bindings, layouts and entry points; it runs at build time and in development, and is never part of a running Game.
_Avoid_: Shader translator, shader cross-compiler

**Shader Variant**:
One permutation of a Shader, produced by switching on a declared set of toggles, compiled ahead of time.
_Avoid_: Permutation, shader key, specialisation (specialisation means pipeline override constants, which the RHI does not have)

### Spatial content and Renderers

**Transform**:
The position, rotation and scale that place an Entity in a World; 2D and 3D Entities use the same one, and an Entity's Transform can be relative to a parent Entity.
_Avoid_: Position, placement, Transform2D

**Camera**:
A Component that defines a view into a World (projection, viewport and the Render Layers it shows) and the target it draws into, either the Surface or an offscreen texture; 2D views are orthographic Cameras.
_Avoid_: View, viewport (a viewport is only a Camera's screen region)

**Render Layer**:
A named group that renderable Entities belong to, which a Camera uses to choose what it draws.
_Avoid_: Layer (ambiguous with tilemap and sorting layers), culling mask

**Renderer**:
A set of Render Systems, shipped as an optional package, that draws one kind of content (the 2D Renderer, the 3D Renderer or the GUI Renderer) through the Graphics Service; a game may use any of them, all, or its own.
_Avoid_: Render pipeline, graphics engine

### Particles

**Particle**:
A short-lived, purely cosmetic quad that an Emitter spawns, simulates and draws on the GPU; it is never an Entity and the CPU never reads its state.
_Avoid_: Entity, sprite, bullet (gameplay objects that need exact state or hit-testing are Entities)

**Emitter**:
A Component that plays one Emitter Definition on an Entity, spawning Particles at that Entity's Transform.
_Avoid_: Particle system, effect

**Emitter Definition**:
The stored, reloadable description of one Emitter's shape, spawning, forces, curves and Material; a compound visual such as an explosion is a Scene of several Entities that each have an Emitter.
_Avoid_: Effect, particle system, prefab

### Audio

**Audio Service**:
The Service, in the optional Audio package, through which Systems play sounds: it resolves every Voice's gains, rate and priority on the Game thread and sends an Audio Backend one batch of Audio Commands per Frame.
_Avoid_: Sound manager, audio engine, mixer (the Mixer is an asset)

**Audio Source**:
A Component that plays one Audio Clip or Audio Stream on an Entity, at that Entity's Transform when it is spatial.
_Avoid_: Sound emitter, speaker, Emitter (that plays Particles)

**Audio Listener**:
The Component that marks the Entity whose Transform is the point of hearing; exactly one is active per Game.
_Avoid_: Ear, microphone, camera audio

**Voice**:
One playing instance of a sound, started by an Audio Source or a Play call and referred to by a generational handle; it is cosmetic, is never an Entity and is never in a Snapshot.
_Avoid_: Channel, sound instance, Entity

**Audio Clip**:
An Asset holding a short sound fully decoded to PCM in memory when its Asset Set loads.
_Avoid_: Sample, sound file

**Audio Stream**:
An Asset holding a long sound that stays compressed in its Content Pack and is decoded in small chunks just ahead of playback.
_Avoid_: Music track, streamed clip

**Bus**:
A named node in the Mixer's tree that Voices are routed through, with its own gain, mute and ducking, the sum of which reaches the output.
_Avoid_: Channel, group, submix

**Mixer**:
The baked Asset that declares the tree of Buses with their default gains and ducking rules.
_Avoid_: Mixer Backend, audio graph

**Audio Backend**:
The implementation of the audio interface for one output (the Software Backend on a layer's Audio Sink, the WebAudio Backend, the Null Backend, the Offline Backend); it only mixes the Voices it is told to play.
_Avoid_: Backend (that is the RHI's), audio driver, audio engine

**Audio Sink**:
The pull callback a Platform Layer with a real audio device supplies, on that layer's audio thread, which the Software Backend fills with PCM.
_Avoid_: Audio device, output stream

**Audio Lock**:
The state in which the platform denies audio output: in the browser until a user gesture has been received, and on mobile during an interruption, while backgrounded or after the output route is lost.
_Avoid_: Autoplay block, mute

### Animation

**Animator**:
The Component on a skeleton's root Entity that holds its playing Animation Slots and is evaluated into the Pose each Frame; it is cosmetic, never replicated and never predicted.
_Avoid_: Animation controller, state machine (the engine has none), Animation Component

**Animation Slot**:
One of a small fixed number of entries in an Animator, each playing a clip with its own time, speed, weight, optional joint mask and additive flag; the Animator blends them into one pose.
_Avoid_: Layer, track (a track is part of a clip), state

**Animation Clip**:
An Asset of keyframed joint and morph-weight tracks imported from a glTF, addressed by joint name so any Skeleton with matching names can play it.
_Avoid_: Animation, take, motion

**Skeleton**:
An Asset holding a glTF skin's named Joints, inverse bind matrices, rest pose and IK Chains; an Entity plays it through an Animator.
_Avoid_: Rig (rig data is what a Skeleton holds), armature, bone hierarchy

**Joint**:
One named node of a Skeleton, never an Entity.
_Avoid_: Bone, node

**Pose**:
The derived per-World set of joint matrices of every Skeleton, rebuilt each Frame from Animators and never stored in a Snapshot.
_Avoid_: Skeleton state, bone transforms

**Socket**:
A Component that attaches an Entity to a Joint of a skeleton's root Entity, so it follows that Joint.
_Avoid_: Attachment point, bone parent

**Skin Palette**:
The per-Frame matrices of a skinned mesh's Joints that the 3D Renderer reads from a storage buffer to skin vertices, supplied by the Animation package through a contract in the shared rendering foundation.
_Avoid_: Bone buffer, matrix palette

**Morph Target**:
A set of per-vertex offsets of a mesh that is blended in by a weight; the weights are animated by clips.
_Avoid_: Blend shape, shape key

**IK Chain**:
Named rig data in a Skeleton that declares the Joints, solver (two-bone, CCD or look-at), angle limits and axes of one inverse-kinematics setup.
_Avoid_: Constraint (the Entity that engages a chain is an IK Constraint), limb

**IK Constraint**:
An Entity with a Component that engages one IK Chain of a Skeleton with a target Entity, an optional pole Entity and a blend weight.
_Avoid_: IK rig, IK handle

**Sprite Clip**:
An Asset of Sprites with per-frame durations, a direction and a loop mode, played by a Sprite Animator; Aseprite frame tags import as Sprite Clips.
_Avoid_: Flipbook, sprite animation, tag

**Animation Event**:
A marker (clip, time, id) baked with a clip that sends an Event when playback crosses it.
_Avoid_: Notify, animation callback, frame event

**Root Delta**:
The per-Frame translation and rotation of a clip's root Joint when it is imported with `rootMotion: extract`, published on the Animator for Systems to use; the engine never applies it.
_Avoid_: Root motion (the technique), motion delta

### Input

**Input Snapshot**:
The immutable record of input for one Fixed Update, or for a whole Frame as the Variable Update sees it: which controls are held, which were pressed or released within it, and the timestamped events that fell inside it, all after Input Consumption. Events newer than the last Fixed Update's slice of time belong to the next Frame's.
_Avoid_: Input frame, input state

**Local Player**:
A numbered slot of the Game to which input devices are assigned and whose actions are read separately from other players'; a single-player Game uses player 0. A slot keeps its device when the device disconnects and takes it back on reconnect.
_Avoid_: User, controller index

**Action**:
A named thing a player can do or express, declared by the Game in code as a button, a one-dimensional axis or a two-dimensional axis, whose value the bindings produce from device input.
_Avoid_: Input, command (a Command is a recorded request), key mapping

**Action Map**:
A named group of Actions that a Local Player can have active or inactive; active maps form a stack in which an exclusive map hides the controls it uses from the maps below it.
_Avoid_: Input context, input layer

**Action State**:
The values of a Game's Actions for one Local Player in one Fixed Update, or in one Frame for the Variable Update, kept in a per-World value so Snapshots, prediction, Recordings and a Server can supply it.
_Avoid_: Input state (that is the Input Snapshot), controller state

**Binding**:
The link from device controls to one Action: a control, a composite of controls, or a chord, with its processing; an Action may have several. Defaults ship as an asset and a player's changes are kept apart as Binding Overrides.
_Avoid_: Key map, control scheme

**Binding Overrides**:
A player's own changes to the default Bindings, kept in the user-data Storage Area and laid over the defaults.
_Avoid_: Custom bindings, key config

**Gesture**:
A pattern in pointer input that the engine recognises above the Platform Layer, such as a double tap, long press, drag or pinch, and reports as an Event.
_Avoid_: Touch event, pointer event (those are Input Batch records)

### In-game GUI

**GUI**:
The retained-mode user interface a game shows its players (menus, HUD, inventory, text entry), built as a persistent tree of nodes that keeps focus, animation and layout between Frames.
_Avoid_: UI toolkit, widgets, canvas

**Debug UI**:
The separate immediate-mode interface for developer tooling and debug overlays (inspectors, profilers, consoles), rebuilt every Frame; it shares text, drawing and input routing with the GUI but not its node tree.
_Avoid_: Dev GUI, ImGui, debug GUI

**GUI Root**:
An Entity that names the Camera or Surface a GUI tree draws into and the order it is drawn in; a World may have several, such as a HUD and a pause menu.
_Avoid_: Canvas, screen, UI document

**Theme**:
A swappable set of named styles, each with a look for every interaction state, that GUI nodes take their appearance from.
_Avoid_: Skin, stylesheet

**Focus**:
The GUI node that currently receives keyboard, gamepad and text input, moved by pointer, touch, keyboard or gamepad navigation.
_Avoid_: Selection, active control

**GUI Renderer**:
The Renderer that draws the GUI and the Debug UI in screen space, after the 2D and 3D Renderers, from one shared list of draw commands.
_Avoid_: UI pass, overlay renderer

**Input Consumption**:
A GUI or Debug UI marking an input event in the Frame's Input Batch as handled, so that game input sees only the events left over; the Input Batch itself is never altered.
_Avoid_: Input blocking, input capture (capture means a control holding the pointer)

**Tween**:
A Component that moves a GUI node's opacity, offset or scale from one value to another over a duration with an easing, on unscaled time, and sends a completion Event.
_Avoid_: Animation (that is the Animation package), transition (a transition is declared in a Style and runs on its own when a node's state changes)

### Text

**Font Stack**:
An ordered list of font families a style names for text; each grapheme cluster is drawn from the first font in the stack that has a glyph for it. Fonts come only from game assets, never from the operating system.
_Avoid_: Fallback chain, font family (a family is one entry in a stack)

**Font Family**:
A named set of font faces that differ only in weight and italic (regular, bold, italic and so on), as one asset that a Font Stack lists and that rich text picks a face from; the engine never synthesises a missing weight or italic.
_Avoid_: Font (a font is one face's file), typeface

**Glyph Atlas**:
A GPU texture that holds the rendered glyphs of a font, filled on demand as text needs them, from which all text is drawn.
_Avoid_: Font texture, glyph cache

**Text Layout**:
The result of fitting a piece of text and its style into a width: lines, positioned glyphs and the caret and selection geometry; it is derived from the text and never stored.
_Avoid_: Text mesh, text block

**Text Store**:
The World-owned, handle-addressed store of immutable text values and their spans, which the Snapshot serialises; text is never held in a Component itself, only referred to by Text Handle.
_Avoid_: String pool, string table (a String Table is a localised asset), interned string (a Game-wide identifier, not editable content)

**Text Handle**:
The value a Component holds to refer to one text value in its World's Text Store; it belongs to that World, is never sent over the network, and changes whenever the text it refers to changes.
_Avoid_: String id (an id in a String Table), text pointer, string reference

**Span**:
A range of a text value that carries its own look or meaning (colour, size, weight, an inline image, a link tag), stored beside the text as plain data.
_Avoid_: Run (a run is a shaped stretch of one font in a Text Layout), markup, tag

**Caret**:
The insertion point of an editable text, sitting between two grapheme clusters, with an affinity that says which of the two visual positions it takes where text direction changes or a line wraps.
_Avoid_: Cursor (the cursor is the pointer's image), insertion marker

**Selection**:
The contiguous range of an editable text between an anchor and the caret; it is contiguous in the text's logical order and may be drawn as several rectangles where the text changes direction.
_Avoid_: Highlight, marked text (marked text is a Composition)

**Composition**:
The not-yet-committed text an input method is building for the Focus node, shown in place with an underline and committed to the text as one edit when it ends.
_Avoid_: Preedit, marked text, IME text

**Text Edit State**:
The small per-node record of an editable text's caret, selection anchor and scroll offset, kept on the node's Entity so that Snapshots, Reload and Scenes carry it.
_Avoid_: Editing buffer (the text itself is the stored value), cursor state

**Localised Reference**:
A text value that names a String Table entry and its arguments instead of holding text, so what it shows follows the current Locale without any change to the World.
_Avoid_: Translated text, key (a key is the name inside a String Table)

**String Table**:
A localised set of text strings stored as an asset, keyed by string id for one locale, from which text looks up what to show.
_Avoid_: Resource file, translation file

**Locale**:
A language and region (such as `fr-CA`) that text, plurals and number, date and list formatting follow; a Game declares the Locales it supports and one default, and the engine keeps one current Locale that can change while the Game runs.
_Avoid_: Culture, language, region

### Assets and content

**Asset**:
A piece of game content (texture, sound, Shader, Scene and so on) built from a source file in the game's content folder and loaded by its Asset Id at run time.
_Avoid_: Resource (a Resource is per-World game state), content item, file

**Asset Id**:
The stable 64-bit identity of an Asset, derived from its project-relative source path (and, for a Sub-asset, the name of its part of the file); it is the same in code, in Scenes, in Snapshots and over the network.
_Avoid_: GUID, path, handle

**Asset Reference**:
A typed value a Component, Scene or Snapshot holds to point at an Asset; it carries only the Asset Id, and the Asset Service turns it into the loaded Asset when it is used.
_Avoid_: Handle (a GPU handle is a different thing), path, pointer

**Asset Set**:
A named list of Assets, folders or Scenes that a game loads and unloads together, with everything they depend on; Assets are kept loaded while any request or loaded Set holds them.
_Avoid_: Bundle, group (a System Set is a different thing), level pack

**Sub-asset**:
An Asset that comes from a named part of a source file (one mesh of a glTF, one Sprite of a sheet, one Style of a Theme, a collision shape generated for a mesh), with its own Asset Id formed from the file's path and the part's name.
_Avoid_: Child asset, embedded asset

**Scene Instance**:
The Entities one spawn of a Scene creates, all descended from one root Entity that spawn returns; destroying the root destroys the instance.
_Avoid_: Prefab instance, scene object

**Material**:
An Asset that pairs a Shader with the values and textures it draws with, plus a small set of draw state such as blending and culling.
_Avoid_: Effect, shader (a Shader is the program, a Material is one use of it)

**Sprite**:
An Asset naming a rectangle of a texture page with its pivot, trim and optional 9-slice borders, that the 2D Renderer draws; it comes from an atlas the build packs or from a sheet another tool packed.
_Avoid_: Image, frame, texture (a texture is the whole page)

**Atlas**:
An asset that lists loose images for the build to pack together into pages, producing their Sprites.
_Avoid_: Sprite sheet (a sheet is packed by another tool and imported as it is), texture atlas

**Tilemap**:
An Asset of tile layers over a tileset in an orthogonal, isometric or hex grid, drawn by the 2D Renderer; its tiles are not Entities and in V1 it cannot be edited at run time.
_Avoid_: Level, map, tile Entities

**Light**:
A Component that lights what the 2D Renderer draws within a radius of its Entity, as a point or a cone (a spot), with a colour, an intensity and whether Light Hulls block it; an ambient light lights everything equally.
_Avoid_: Lamp, torch, shader

**Light Hull**:
The outline of a shape that blocks a Light's rays, built from a polygon (a shadow caster's box, or an occluder object of a Tilemap) by the hull builder, which refuses outlines that are degenerate or cross themselves.
_Avoid_: Shadow mesh, collider (a Collider is physics, a hull only blocks light)

**Collision Mesh**:
A convex hull or triangle mesh that the build generates from a source mesh and a Collider refers to as an Asset.
_Avoid_: Physics mesh, hitbox

**Build Id**:
A hash of the engine version, the importer versions and the Asset catalog, stamped on every Content Pack and the same across Target Profiles; Games that differ in it do not connect.
_Avoid_: Version, content version

**Target Profile**:
The platform and the set of Backends one build is made for; baked output is produced and packed per Target Profile.
_Avoid_: Configuration, platform (a platform is served by a Platform Layer)

**Content Pack**:
A shipped file of baked Assets with an index, readable by byte range; a game ships one or more for each Target Profile.
_Avoid_: Archive, bundle, PAK

**Content Area**:
The read-only, asynchronous, path-free place a Platform Layer offers for reading a game's Content Packs, separate from the writable Storage Areas.
_Avoid_: Asset folder, content directory

### Networking

**Server**:
A Game whose Worlds are the authority for replicated state; Clients mirror it. A Game that also plays locally (a listen server) is still a Server.
_Avoid_: Host (that means the Platform Layer's relationship to the Game), master

**Client**:
A Game that mirrors replicated state from a Server and sends it input.
_Avoid_: Peer, remote

**Replication**:
A Server sending the changes to Components marked for replication, so that Clients' Worlds mirror its own; Components not marked never leave the machine.
_Avoid_: Sync, state sync

**Network Id**:
The identity of a replicated Entity that is the same on every machine, because Entity handles belong to one World and are never sent.
_Avoid_: Network entity, global Entity id

**Connection**:
A link between two Games over a Transport, bound to one World at a time.
_Avoid_: Session, socket

**Transport**:
A way of carrying bytes between Games that differs per platform, such as UDP sockets natively or WebSocket in the browser.
_Avoid_: Socket, driver, backend (backend means a graphics API)

**Channel**:
A delivery guarantee a Connection offers (unreliable sequenced, reliable ordered, reliable unordered); the Transport may provide a stronger guarantee than the Channel asks for.
_Avoid_: Stream, lane

**Message**:
A typed one-off packet sent over a Channel for something that happened rather than state that persists, such as a player's input; it arrives in the receiving World as an Event.
_Avoid_: RPC, packet, command

**Prediction**:
A Client simulating its own Entities ahead of the Server using its own input, then correcting them to the Server's state when that state arrives.
_Avoid_: Client-side simulation, rollback (rollback means resimulating a whole shared World between peers)

**Prediction Set**:
The System Set a Client marks for Prediction, re-run over the predicted Entities after each correction from the Server.
_Avoid_: Rollback set

### Physics

**Body**:
A Component that makes an Entity take part in physics as static (never moves), kinematic (moved by game code, pushes others) or dynamic (moved by the simulation).
_Avoid_: Rigid body (the only kind V1 has), actor, physics object

**Collider**:
A Component that gives an Entity's Body its shape, filtering layers and material; one Entity may have several for a compound shape.
_Avoid_: Hitbox, collision mesh (a collision mesh is an Asset a Collider may refer to), trigger

**Sensor**:
A Collider that reports overlaps but has no physical response.
_Avoid_: Trigger, trigger volume

**Contact Event**:
An Event the physics step sends when two Colliders begin or end touching, or when something enters or leaves a Sensor, for Bodies that asked to be told.
_Avoid_: Collision callback, hit

**Physics Scene**:
The derived, per-World structure physics builds from the World's Bodies and Colliders to find and resolve contacts and answer spatial queries; it is never stored in a Snapshot and is rebuilt when needed.
_Avoid_: Physics world (a World is the ECS container), simulation state (the authoritative state is in Components)

**Physics Query**:
A synchronous question put to a Physics Scene (a ray, a swept shape or an overlap test) that answers with what it hits.
_Avoid_: Raycast (one kind of query), trace

### Testing

**Oracle**:
Anything an automated test compares the engine's output against: a native tool, a specification corpus, a naive reference model, or another configuration of our own code. Native Oracles run in CI and development only, are never shipped, and are never required on an author's machine.
_Avoid_: Reference implementation (one kind of Oracle), ground truth, golden (a golden is a stored expected output)

**Recorded Oracle Output**:
The stored result of running a native Oracle over a fixed input corpus, committed so tests can compare against it without the Oracle installed; a scheduled run against the live Oracle fails when it has drifted.
_Avoid_: Snapshot (a Snapshot captures World state), fixture, cached result

**Conformance Suite**:
A shared set of Cases that every implementation of one public interface (a Backend, a Platform Layer, a Transport) must pass; the suites for these interfaces ship as a package so out-of-tree implementers can run them.
_Avoid_: Test suite (too general), compliance tests

**Case**:
One test in a Conformance Suite or another portable suite: a name, capability tags and a body, registered by a source generator so any host can run it without reflection.
_Avoid_: Test method, fact, scenario (a scenario is the headless run a Case may drive)

**Recording**:
A captured Game session made by the dev launcher: a start state, then every Frame Request and Input Batch in order, with optional expected Platform Commands and World-hash checkpoints, replayable on the headless layer.
_Avoid_: Replay file, demo, capture, Snapshot (a Snapshot is one World state, not a run)

**Equivalence Harness**:
The test machinery that runs one headless scenario or Recording under several configurations of our own code (serial or parallel scheduling, scalar or SIMD paths, interrupted by a Snapshot restore or Reload) and compares World state every Frame.
_Avoid_: Determinism test, fuzzer

**Frame Budget**:
The frame time a stress demo must fit in (one frame of 60 Hz, 16.7 ms); a step of the Ladder holds it when the demo's meter judges that step's frames to fit, the 3D demo by the mean frame interval and the 2D demo by the median of the settled frames (ADR 0044, ADR 0045).
_Avoid_: Frame cap, performance target (the target is a load, which the budget judges)

**Ladder**:
The ordered steps of load (instances, or sprites with Particles and physics bodies) that a stress demo climbs, each judged against the Frame Budget, so the demo can report whether its target step held and where the budget first broke.
_Avoid_: Benchmark, difficulty levels

**Merge Gate**:
The deterministic set of checks every change must pass before it merges, run only on hosted runners with fixed seeds and no GPU hardware.
_Avoid_: PR checks, smoke tests

**Hardware Lane**:
The checks that need a real GPU (differential D3D12 execution of DXIL, image tests on real drivers), run on one self-hosted runner nightly and on every release candidate; it never gates a merge but a release requires it green.
_Avoid_: GPU CI, self-hosted tests

**Mac Lane**:
The one build lane that runs every macOS check on a Mac, by a contributor or on a hosted runner once macOS is built; its results are evidence attached to the project and never a gate.
_Avoid_: macOS CI, Apple lane

### Repository layout

**Dependency Allow-list**:
The one checked-in file naming, for every project, exactly which other projects it may reference; anything not listed is forbidden, and the Merge Gate fails on an unlisted edge or a cycle.
_Avoid_: Layering rules, tiers, architecture rules

**Browser Family**:
The assemblies that may use browser-only mechanisms such as `[JSImport]`: the browser Platform Layer, the WebGPU Backend, the browser Audio Backend and the browser Transport.
_Avoid_: Web packages, JS packages

**Build SDK**:
The package of build props and targets that every Game Module and Launcher references, which wires the shader and content build, the analyzers and the Release compile-out of dev-only features.
_Avoid_: Game template, build tools (the tools themselves are separate)

### Versioning and stability

**Engine Version**:
The one version number shared by every published package in a release, tagged `vX.Y.Z`.
_Avoid_: Package version, library version

**Stable API**:
The game-facing public API, which after 1.0 breaks only in a major version and is deprecated for at least one minor release first.
_Avoid_: Public API (the Unstable API is public too), frozen API

**Unstable API**:
A public API that may break in any minor release and is announced in the release notes: every SPI, the Command Stream and browser message layouts, and the lighting shader modules Renderers publish.
_Avoid_: Internal API (it is public), experimental API, preview API

**Interface Version**:
The integer each SPI carries and checks at start-up or handshake, bumped on every breaking change to that SPI.
_Avoid_: SPI version, protocol version (that is one case of it)

**Change Fragment**:
A small file in `changes/` that every PR touching public API or an SPI must add, giving the kind of change and a before-and-after migration note; the release notes are generated from them.
_Avoid_: Changelog entry, release note (those are what is generated)
