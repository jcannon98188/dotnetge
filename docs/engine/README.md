# DotNetGE engine documentation

These pages describe what the code does today. The [ADRs](../adr) say what was decided and why; where the code differs from an ADR or a feature is unbuilt, the page says so plainly, and the full list is in [Status and known gaps](../../README.md#status-and-known-gaps) in the top-level README. Terms are those of [GLOSSARY.md](../../GLOSSARY.md); ADRs are linked by number rather than restated.

## Reading order

| Page | Read it for |
| --- | --- |
| [Architecture](architecture.md) | The layers, the packages and what may reference what, the Frame loop. Start here. |
| [The ECS](ecs.md) | World, Entities, Components, Systems, Queries, scheduling, Command Buffers, Change Versions, Snapshots, Scenes, determinism. |
| [Core services](services.md) | Assets and Content Packs, Input and Actions, Audio, Text, Net, Physics 2D and 3D, Animation, GUI, Particles. |
| [Rendering](rendering.md) | The RHI, Backends, the Shader Compiler, the Graphics Service, the Renderers, presenting to a Surface, Surface loss. |
| [Platform layers](platform-layers.md) | The Platform Layer contract, desktop (SDL3), browser (Shim and Worker Host), headless, and the Launcher. |
| [Build and test](build-and-test.md) | Build lanes, Cases, Oracles, goldens, Recordings, the Merge Gate, the Hardware Lane, the release pipeline. |
| [Performance baseline](performance.md) | The frame-time harness, how to reproduce it, the first stored baseline with its hardware, noise, allocation findings and what is unmeasured. |
| [Writing a game](writing-a-game.md) | A walkthrough built from the sample game, Crate Dash. |
| [Glossary pointers](glossary-pointers.md) | Where each group of terms is defined and which ADR governs it. |

## The shape of the engine in one paragraph

A **Game** owns one or more **Worlds** and the **Services** they share. It has no loop of its own: a **Platform Layer** calls `Game.Frame` with a **Frame Request** and an **Input Batch**. Each Frame the Game pumps its assets, runs the Input Phase, then zero or more **Fixed Updates**, then one **Variable Update**, then the Render Phase, through the **Systems** of each World. Rendering goes through the **Graphics Service** to the **RHI**, which has a **Backend** for each graphics API. A **Launcher** is the thin project that links one Platform Layer and the Backends it needs and starts the Game, whose code lives in a shared **Game Module**.

## Conventions on these pages

- Code snippets are taken from `samples/CrateDash` or were compiled against the packages in this repository. Types in the `DotNetGE.*` namespaces are API, and most of it is Unstable ([ADR 0030](../adr/0030-all-packages-version-in-lockstep-with-stable-and-unstable-api-tiers.md)).
- Paths are relative to the repository root unless they begin with `../`.
- A page names a diagnostic id (`DNGE0006`, `DNGECO011`) when the build enforces the rule it is describing.
