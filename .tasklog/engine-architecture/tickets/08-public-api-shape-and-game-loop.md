---
kind: ticket
title: Public API shape and game loop
status: resolved
type: grilling
created: 2026-12-11
updated: 2026-12-11T02:13:44Z
---

## Question

What does the engine's public surface look like to a game author? Decide the entry point and host (MonoGame-style Game class with Initialize/Update/Draw vs a builder/app model), how that host owns ECS worlds and system scheduling, the fixed vs variable timestep loop, and how the same code runs on desktop and browser (single-threaded main loop, requestAnimationFrame). Settle the vocabulary for GLOSSARY.md (Game, World, System, Component, Entity, etc.). Check against macOS/mobile/console.

## Answer

Decided with the user (grilling session). Detail lives here; vocabulary is in `GLOSSARY.md` and the core call is recorded in `docs/adr/0001-tick-driven-systems-first-game-host.md`.

**Boundary:** this ticket owns entry point, lifecycle, frame loop, timestep and shared vocabulary. ECS storage/queries/scheduling internals belong to the ECS data model ticket; rendering, GUI and HMR to their own tickets.

1. **Entry model: hybrid.** A MonoGame-recognisable `Game` host owns the Worlds and the schedule. No per-frame `Update`/`Draw` overrides. Gameplay logic lives in Systems; simple games can add lambda/function Systems.
2. **Lifecycle hooks:** `Initialize` (build Worlds, register Systems), `LoadAsync` (async asset loading because the browser cannot block; first Frame waits for it), `Shutdown`.
3. **Tick-driven core.** The Platform Layer calls the Game once per Frame; `Run()` is a blocking convenience only on platforms that allow it.
4. **Timestep.** Fixed Updates at a configurable rate (default 60 Hz), zero or more per Frame, then one Variable Update and render with an Interpolation Alpha. Large deltas are clamped (hidden tab, debugger pause).
5. **Phases:** Startup, FixedUpdate, Update, Render, Shutdown. Ordering of Systems within a Phase is the ECS ticket's job.
6. **Worlds:** a default World, additional named Worlds allowed, each with its own schedule, advanced in registration order. Entity movement between Worlds is left to the ECS ticket.
7. **Services:** reach Systems only through source-generated injection; no static singletons. Declaration syntax and what counts as a resource are left to the ECS ticket.
8. **Platform onboarding:** game code lives in a shared library; each platform has a thin launcher project; platform is chosen at build time, never discovered at runtime; templates generate launchers.
9. **Time:** `Time` exposes fixed delta, variable delta, total time, Interpolation Alpha and a time scale. Scale 0 pauses Fixed Updates only; Variable Update, Render and GUI keep running.
10. **Suspend/resume/focus:** delivered by the Platform Layer as engine events; no Frames while suspended; the delta clamp covers resume.
11. **Headless Platform Layer** is first-class (dedicated server, tests) with manual stepping.
12. **Exceptions in a System:** abort the Frame and route to a `Game` error handler. Dev/HMR default: pause and wait for reload. Release default: log, then crash, unless the game installs its own handler.
13. **Scenes and game states** are deferred to the 2D and 3D split and scene model ticket; Worlds stay general enough not to preclude any approach.

**Design-for check (macOS, mobile, console):** tick-driven core fits platforms that own the loop; suspend/resume events cover mobile; build-time launchers and injection involve no runtime discovery or JIT reliance; nothing assumes a desktop window.

**Surfaced by the research results, becoming new tickets:** the browser V1 runtime strategy (NativeAOT is not available for browser WASM in .NET 11) and the native-dependency policy for the Platform Layer (SDL3 vs own layers).
