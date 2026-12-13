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
The thing the renderer draws into, described to it by the Platform Layer with its size and display scale; the renderer never sees the windowing library behind it.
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

**Frame**:
One pass of the Game's work, requested by the Platform Layer: zero or more Fixed Updates, then one Variable Update, then rendering.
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
A named stage of the Frame in which Systems run: Startup, FixedUpdate, Update, Render or Shutdown.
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

**Graphics Service**:
The Service through which Systems reach the RHI: it owns the one GPU device and the presentation target for the Surface, hands out the current frame's backbuffer and Command Encoders, and paces the CPU against the GPU.
_Avoid_: Renderer, graphics manager, GraphicsDevice

**Command Encoder**:
A single-use recording object a System fills with GPU work, which the Graphics Service submits in System order at the end of the Render Phase.
_Avoid_: Command Buffer (that means the recorded list of Entity changes), command list

**Baseline**:
The limits and texture formats that every Backend guarantees, equal to WebGPU's defaults, so engine and game code can rely on them without checking.
_Avoid_: Minimum spec, lowest common denominator

**Feature**:
A capability above the Baseline, such as bindless access, mesh shaders or ray tracing, that a Backend advertises and code queries at runtime before using.
_Avoid_: Extension, capability flag

**Requirement**:
A Feature (required or optional) or a minimum Limit above the Baseline that a Renderer, Shader or Game declares it needs; checked at build time where it can be and at start-up against the actual GPU.
_Avoid_: Dependency, capability check

**Shader**:
A GPU program written in WGSL, with imports and variant toggles, that the Shader Compiler turns into Shader Modules; engine and game authors write Shaders the same way.
_Avoid_: Effect, material (a material is a use of a Shader), HLSL or GLSL source

**Shader Module**:
The compiled form of one Shader Variant for one Backend: a precompiled blob tagged with its format (SPIR-V, DXIL, WGSL, later MSL), which the RHI accepts but never compiles.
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

### Text

**Font Stack**:
An ordered list of font families a style names for text; each grapheme cluster is drawn from the first font in the stack that has a glyph for it. Fonts come only from game assets, never from the operating system.
_Avoid_: Fallback chain, font family (a family is one entry in a stack)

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

**String Table**:
A localised set of text strings stored as an asset, keyed by string id for one locale, from which text looks up what to show.
_Avoid_: Resource file, translation file

### Assets and content

**Asset**:
A piece of game content (texture, sound, Shader, Scene and so on) built from a source file in the game's content folder and loaded by its Asset Id at run time.
_Avoid_: Resource (a Resource is per-World game state), content item, file

**Asset Id**:
The stable 64-bit identity of an Asset, derived from its project-relative source path; it is the same in code, in Scenes, in Snapshots and over the network.
_Avoid_: GUID, path, handle

**Asset Reference**:
A typed value a Component, Scene or Snapshot holds to point at an Asset; it carries only the Asset Id, and the Asset Service turns it into the loaded Asset when it is used.
_Avoid_: Handle (a GPU handle is a different thing), path, pointer

**Asset Set**:
A named list of Assets, folders or Scenes that a game loads and unloads together, with everything they depend on; Assets are kept loaded while any request or loaded Set holds them.
_Avoid_: Bundle, group (a System Set is a different thing), level pack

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
