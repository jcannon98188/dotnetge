---
kind: ticket
title: ECS data model and scheduling
status: resolved
type: grilling
created: 2026-12-11
updated: 2026-12-11T02:24:20Z
---

## Question

What is the ECS design? Decide archetype vs sparse-set storage, component constraints (unmanaged structs only? managed components?), entity identity and generations, source-generated queries and system wiring (no reflection), system ordering/scheduling and parallelism (including the single-threaded WASM case), structural changes and command buffers, and how it stays NativeAOT/trim-safe. Check against the AOT and design-for constraints.

## Answer

Decided with the user (grilling session). Vocabulary is in `GLOSSARY.md` (Tag, Query, Command Buffer, System Set, Event, Resource, Service sharpened); the core calls are recorded in `docs/adr/0002-unmanaged-components-in-archetype-chunks.md` and `docs/adr/0003-generated-systems-with-declared-access-and-serial-equivalent-execution.md`.

**Boundary:** this ticket owns the ECS data model, scheduling and system wiring. Hierarchy and relationships go to the 2D and 3D split and scene model ticket; the HMR and networking details go to their own tickets.

**Decisions**
1. **Build our own ECS core**, rather than adopt Arch, Friflo, DefaultEcs or TinyEcs; borrow ideas and benchmark against them.
2. **Archetype storage** in fixed-size chunks, structure-of-arrays, one column per Component. No sparse-set hybrid in V1, but nothing precludes it later. Tags are zero-size Components that live only in the archetype signature.
3. **Components are `unmanaged` structs only.** Managed or heavy data lives in Services, Resources or asset stores, referenced by handle. Interned-string and fixed-buffer helpers ship in V1. No managed-Component escape hatch.
4. **Entity identity:** 64-bit handle, 32-bit index plus 32-bit generation, World-local, no World id embedded. Debug builds check for a handle used in the wrong World.
5. **Parallelism:** Systems declare read/write access, derived by the generator from their parameters. System-level parallelism on desktop is part of the architecture; the single-threaded executor is the reference semantics and the only one on browser WASM. Parallel and serial results must match a deterministic serial order. Whether V1 ships the parallel executor is a build-planning call.
6. **Chunk memory:** raw unmanaged memory (`NativeMemory`) behind one non-generic `Chunk`; typed access only through generated code. Chunk size is tuned during build.
7. **Component declaration:** `[Component] partial struct`; the generator adds `IComponent`, so engine APIs constrain on `where T : unmanaged, IComponent`. Zero-size structs are Tags.
8. **System declaration:** attributed methods such as `[System(Phase.Update)] static void Move(Query<...> q, in Time time)`. Parameters are Queries, Services, Resources and Events. Persistent state lives in Resources or Components, not fields. A per-entity sugar form (`ref` = write, `in` = read) sits over the same generated Query. Lambda Systems use the same shape.
9. **Structural changes** during iteration go through Command Buffers, applied at scheduler-inserted sync points and always at the end of a Phase. Immediate changes are allowed only outside iteration and are an error during it. Reserved handles let a System refer to an Entity it created mid-frame.
10. **Resources vs Services:** a Resource is a World-scoped singleton that may hold managed data; a Service is a Game-scoped engine facility. Both are injected the same way and both count in access declarations.
11. **Moving an Entity between Worlds** is a transfer by copy through a Command Buffer: a new Entity in the destination, the original destroyed at the next sync point, `Entity` fields inside the transferred set remapped by generated code, references to Entities outside it invalidated.
12. **Order within a Phase:** explicit `After`/`Before` constraints and System Sets, topologically sorted, with registration order as the stable tie-break (engine Systems first, then the game's). Unconstrained conflicting Systems are not an error. Cycles are a build-time analyzer diagnostic.
13. **Component IDs:** a dense runtime index assigned at Game start in a deterministic order, plus a stable 64-bit name hash for serialization and the network. Hash collisions are detected at startup. No open generic Components in V1.
14. **Query shape:** access in the type arguments, `Query<Write<Position>, Read<Velocity>, With<Player>, Without<Dead>>`, with `Optional` also available. The generator emits only the closed arities the game uses.
15. **Events:** typed, unmanaged, double-buffered per Frame, injected as writer and reader parameters, counted in access. No observer callbacks or Component add/remove hooks in V1.
16. **Change detection:** per chunk column version stamps and a `Changed<T>` Query filter, at chunk granularity only. Entity and Component add/remove are surfaced as opt-in structural Events emitted when a Command Buffer applies.
17. **Hierarchy and relationships** are not in the ECS core. They go to the scene model ticket, with a design-for constraint that Entity and chunk layout must leave room for them.
18. **Dynamic query API:** an untyped, ID-keyed API over the same chunks for serialization, save/load, network snapshots, debug inspectors and HMR. Not for gameplay.
19. **Disabling an Entity** uses a built-in `Disabled` Tag that Queries exclude by default. No per-Entity enable bit and no per-Component enable bits in V1, with nothing in the layout precluding them.

**Design-for and AOT check**
- No reflection anywhere; Components, Systems, Queries, IDs and wiring are generator output. Unsafe and `NativeMemory` code is confined to `Chunk`.
- Browser (Mono WASM): linear memory never shrinks and is capped at 2 GB, so the chunk allocator needs a reusing pool. Raw `Span`/`ref` access is slow under the Mono interpreter, so browser performance depends on Mono AOT; the spec should state this.
- HMR: System bodies are static methods and can take delta edits. A change to a System's parameters changes its generated wiring, and a change to a Component's fields changes its layout; both are rude edits needing restart or whole-assembly reload. The dynamic API and raw chunks make snapshot and restore across a reload possible; details are for the HMR design ticket.
- Networking: unmanaged Components give byte-copyable snapshots; the stable name hash and dynamic API give identity across builds; serial-equivalent scheduling supports replication and lockstep experiments.
- macOS, mobile and console: no JIT, no dynamic loading and no desktop-only assumption; the ECS does not touch rendering, so it does not constrain a Metal backend.

**Left to other tickets:** hierarchy, scenes and game states (2D and 3D split and scene model), HMR re-layout and restore (HMR design), replication, rollback and the transport mapping (networking architecture), the GUI's use of Resources and Services (in-game GUI approach).
