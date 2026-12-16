# Architecture

This page covers the repository layers, the packages and the rules about what may reference what, and the Frame loop. [ADR 0029](../adr/0029-one-repo-one-solution-with-explicit-package-boundaries-and-an-allow-listed-dependency-graph.md) (one repo, allow-listed dependency graph) and [ADR 0016](../adr/0016-platform-layer-is-data-in-per-frame-and-recorded-commands-out.md) (the Platform Layer contract) are the governing decisions.

## Repository layers

| Layer | Folder | What lives there | Ships in a game? |
| --- | --- | --- | --- |
| Runtime | `src/` | One assembly per package, each packed to NuGet at one lockstep Engine Version ([ADR 0030](../adr/0030-all-packages-version-in-lockstep-with-stable-and-unstable-api-tiers.md)). | Yes |
| Build-time tools | `tools/` | The content baker, the Shader Compiler, the dev launcher, the binding generator, engine shader compilation. | No. Nothing in a shipping build refers to them. |
| Samples | `samples/` | Crate Dash and an out-of-tree Platform Layer stub. | The sample is the release candidate. |
| Tests | `tests/` | Case suites with CoreCLR, NativeAOT and Mono WASM hosts, MSTest projects, goldens, Recordings. | No |
| Engineering | `eng/` | The build program, the Dependency Allow-list, the Oracle manifest, budgets, the public-API analyzers. | No |

`DotNetGE.slnx` holds all of them. `Directory.Build.props` gives every project `net11.0`, nullable reference types and warnings as errors, and defines the Engine Version (`0.1.0`).

## Packages

The runtime packages fall into groups. The arrows in the next diagram follow the Dependency Allow-list (`eng/dependencies.json`); an arrow means "may reference".

```mermaid
flowchart TD
    subgraph Launchers["Launcher (per platform, your project)"]
        Launcher["Launcher"]
    end
    GameModule["Game Module (your Components and Systems)"]

    subgraph Layers["Platform Layers"]
        Desktop["Platform.Desktop (SDL3)"]
        Browser["Platform.Browser"]
        Headless["Platform.Headless"]
    end

    subgraph Backends["RHI Backends"]
        Vulkan["Rhi.Vulkan"]
        D3D12["Rhi.D3D12"]
        WebGpu["Rhi.WebGpu"]
        Null["Rhi.Null"]
    end

    subgraph Renderers["Renderers"]
        R2D["Renderer2D"]
        R3D["Renderer3D"]
        GuiR["Gui.Renderer"]
        Particles["Particles"]
    end

    subgraph Optional["Optional Services"]
        Physics["Physics2D / Physics3D"]
        Audio["Audio"]
        Net["Net"]
        Gui["Gui"]
        Text["Text"]
        Anim["Animation"]
    end

    Graphics["Graphics (Graphics Service, shared rendering foundation)"]
    Rhi["Rhi"]
    Core["Core (ECS, Game, Services)"]

    Launcher --> GameModule
    Launcher --> Desktop
    Launcher --> Vulkan
    Desktop --> Core
    Browser --> Core
    Headless --> Core
    Vulkan --> Rhi
    D3D12 --> Rhi
    WebGpu --> Rhi
    Null --> Rhi
    Graphics --> Rhi
    Graphics --> Core
    R2D --> Graphics
    R3D --> Graphics
    Particles --> Graphics
    GuiR --> Graphics
    GuiR --> Gui
    GuiR --> Text
    Anim --> Graphics
    Physics --> Core
    Audio --> Core
    Net --> Core
    Gui --> Core
    Text --> Core
    GameModule --> Core
```

The Launcher and the Game Module arrows are conventions of a game, not of the allow-list: the allow-list covers the projects in this repository. A real Launcher (see `samples/CrateDash/CrateDash.Launcher.Windows`) references the Game Module, one Platform Layer, the Backends the platform needs, and the Renderers it draws with.

Each package lists its role, its ADRs and its allowed references in its own `README.md`:

| Group | Packages |
| --- | --- |
| Core | `Core` (ECS, the Game, Services, Command Buffers, Change Versions, Text Store, Platform Layer interface types, Transform family, Input Service, Assets, Scenes, Recordings), `Core.Generators` |
| Rendering foundation | `Rhi` (the API and the Backend interface), `Rhi.CommandStream`, `Graphics` (Graphics Service, Camera, Sprite, glTF asset loaders, start-up check), `EngineShaders` |
| Backends | `Rhi.Vulkan`, `Rhi.D3D12`, `Rhi.WebGpu`, `Rhi.Null`, over generated `Bindings.Vulkan` and `Bindings.D3D12` |
| Renderers | `Renderer2D`, `Renderer3D`, `Gui.Renderer`, `Particles` |
| Platform Layers | `Platform.Desktop` (and the `win-x64` and `linux-x64` native packs), `Platform.Browser`, `Platform.Headless`, over `Bindings.Sdl3` |
| Optional Services | `Physics.Common`, `Physics2D`, `Physics3D`, `Animation`, `Sampling`, `Audio`, `Audio.Browser`, `Net`, `Gui`, `DebugUi`, `Text` |
| Tests as packages | `Testing.Cases`, and the Conformance Suites `Conformance.Rhi`, `Conformance.Platform`, `Conformance.Net`, `Conformance.Audio` (a skeleton) |
| Build support | `Sdk` (MSBuild props and targets), `Launcher.Generators` (Requirements and the Boot Manifest) |

`Net.Browser` exists and is empty on purpose: a browser uses the WebSocket Transport in `Net`.

## Dependency rules

The build enforces these in the `check` lane, which every other lane runs first (`eng/Build/RepoChecks.cs`).

- **Deny by default.** `eng/dependencies.json` names, for every project, exactly which projects and NuGet packages it may reference. A reference that is not listed fails with `DNGE0002` (project) or `DNGE0003` (package), and a project missing from the file fails with `DNGE0001`.
- **No cycles** (`DNGE0004`).
- **Every project has a README** (`DNGE0005`) that states its role, its ADRs and a line `Allowed references: ...` (`DNGE0006`). The line must match the allow-list entry, so editing the allow-list means editing that line in the same change.
- **No iOS or Android** runtime identifiers, target frameworks or native packs (`DNGE0007`, [ADR 0033](../adr/0033-mobile-and-console-are-designed-for-through-an-append-only-lifecycle-and-surface-contract-with-no-mobile-code-in-v1.md)).
- **No `AssemblyLoadContext`** outside the dev launcher (`DNGE0008`). A Game Module is never loaded dynamically in a shipped game; the dev launcher loads it into a collectible context only so it can Reload it ([ADR 0004](../adr/0004-hot-reload-is-whole-module-reload-with-snapshot-restore.md)).
- **The Browser Family** is the set of assemblies that may use browser-only mechanisms such as `[JSImport]`: `Platform.Browser`, `Rhi.WebGpu`, `Audio.Browser` and the browser Transport ([ADR 0029](../adr/0029-one-repo-one-solution-with-explicit-package-boundaries-and-an-allow-listed-dependency-graph.md)).
- **Banned APIs** (`RS0030`) and the AOT and trim analyzers are switched on for every project under `src/` and, through `DotNetGE.Sdk`, for every Game Module.
- **API tiers.** The Stable and Unstable API of a package is recorded in its `PublicAPI.Unshipped.txt` and checked by the analyzer in `eng/Api.Analyzers` (`DNGE0301` to `DNGE0303`). A change to those files needs a Change Fragment in `changes/` (`DNGE0201` to `DNGE0204`, [ADR 0030](../adr/0030-all-packages-version-in-lockstep-with-stable-and-unstable-api-tiers.md)). An API is Stable or Unstable; every SPI, the Command Stream and the browser message layouts are Unstable.

## Optional packages and the shared foundation

Rendering, physics, audio, networking, animation, the GUI and particles are optional packages. A game takes what it uses, and a Renderer is just a set of Render Systems that a game adds to its World ([ADR 0010](../adr/0010-rendering-is-a-shared-foundation-with-separate-2d-and-3d-renderers.md)). Two rules keep the packages independent:

- Packages that must cooperate meet in a contract owned by a lower package. For example, Animation publishes each skeleton's Skin Palette to `SkinPalettes` in `Graphics`, and the 3D Renderer reads that table; neither references the other.
- A Renderer never reaches a Backend directly. It records through the Graphics Service and the RHI (see [Rendering](rendering.md)).

## The Frame

A Platform Layer owns the loop. Each iteration it builds a Frame Request (a timestamp from its own clock, the current Surface description and the lifecycle state) and an Input Batch, and calls `Game.Frame`. The Game then runs, in this order (`src/Core/Hosting/Game.cs`):

```mermaid
sequenceDiagram
    participant PL as Platform Layer
    participant G as Game
    participant W as each World's Schedule
    participant GS as Render boundaries (Graphics Service)

    PL->>G: Frame(Frame Request, Input Batch)
    G->>G: advance Time Service, pump Asset Service and Scene spawns
    G->>W: Startup Phase (once per World, first Frame only)
    G->>G: Input Service routes the Input Batch, splits it per Fixed Update
    G->>W: Input Phase (once)
    loop 0 to MaxFixedUpdatesPerFrame times
        G->>W: FixedUpdate Phase
    end
    G->>G: set Interpolation Alpha
    G->>W: Update Phase (the Variable Update)
    G->>GS: BeginRender(Frame Request)
    G->>W: Render Phase
    G->>GS: EndRender (submit Command Encoders in System order, present)
    G->>G: sweep the Text Store if due
    PL->>PL: apply the recorded Platform Commands
```

Details that matter:

- **Time is only what the Frame Requests say.** The Game keeps an exact integer accumulator of elapsed time and runs one Fixed Update per step owed, up to `GameOptions.MaxFixedUpdatesPerFrame` (default 5, default rate `GameOptions.DefaultFixedUpdatesPerSecond`, 60). Steps beyond the cap are dropped. A Frame Request whose timestamp is earlier than the previous one throws, because a Platform Layer's clock is monotonic.
- **The Phases** are `Startup`, `Input`, `FixedUpdate`, `Update`, `Render` and `Shutdown` (`Phase`). Input runs once per Frame, before the Fixed Updates. `Shutdown` runs when the Platform Layer calls `Game.Shutdown`.
- **The Interpolation Alpha** is how far the Frame sits between the last two Fixed Updates (`TimeService.InterpolationAlpha`). Components marked `Interpolated` are drawn between their last two Fixed Update positions by the Renderers.
- **Platform Commands** (quit, the window title, Storage reads and writes, and the other requests the layer supports) are recorded during the Frame and applied by the layer afterwards. Anything that needs an answer gets it back as an event in a later Frame.
- **Suspending** is one final Frame before the OS may freeze the process; the layer then withholds Frames until the Game is resumed ([ADR 0033](../adr/0033-mobile-and-console-are-designed-for-through-an-append-only-lifecycle-and-surface-contract-with-no-mobile-code-in-v1.md)).

## Several Worlds

A Game has a default World (`Game.World`) and may hold more (`Game.AddWorld`). Each World has its own Schedule, Text Store and Change Versions; Services are shared. The network layer binds a Connection to one World at a time, and the dev launcher's Reload supports a single World today.

## Where to go next

- The [ECS](ecs.md) for what a World holds and how Systems run.
- [Platform layers](platform-layers.md) for the contract a layer must meet.
- [Rendering](rendering.md) for what happens in the Render Phase.
