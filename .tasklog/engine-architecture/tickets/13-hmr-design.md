---
kind: ticket
title: HMR design
status: resolved
type: grilling
blocked_by: [5, 9]
created: 2026-12-11
updated: 2026-12-11T02:39:43Z
---

## Question

What is the hot-reload workflow for game developers? Decide the mechanism (MetadataUpdater vs reloadable assembly load context vs both), the boundary between the stable engine host and reloadable game code, what state survives (ECS world, GPU resources, assets), how component-shape changes are handled, and how shader and asset reload fit in. Desktop first; browser as stretch.

## Answer

Decided with the user (grilling session). Vocabulary (Game Module, Reload, Snapshot) is in `GLOSSARY.md`; the core call is recorded in `docs/adr/0004-hot-reload-is-whole-module-reload-with-snapshot-restore.md`.

**Decisions**

*Mechanism and scope*
1. **Whole-assembly reload is the one mechanism.** The game assembly loads into a collectible `AssemblyLoadContext`; state crosses via Snapshot and restore. `MetadataUpdater` delta edits driven by `dotnet watch` are not engineered for (a game run under plain `dotnet watch` outside reload mode may get body-edit reload from the SDK as an unsupported bonus).
2. **V1 is desktop only.** Browser HMR is not precluded: the Snapshot is a plain byte-level contract over the dynamic API (ticket 09, decision 18), and nothing in the reload contract depends on collectible-ALC internals beyond the module entry point.
3. **Reload lives only in a dev launcher** (CoreCLR + JIT, Debug). Shipping launchers reference the game statically, contain no reload code, and stay NativeAOT and trim-safe. The game exposes one generated module entry point, so game code is identical in both modes.

*Boundary and state*
4. **Stable host** (engine, Platform Layer, Game, all Services, World storage) stays in the default ALC. **Reloadable Game Module** is the game assembly (Component, System, Resource, Event types, generated wiring). The host knows the module only through generated descriptor tables and holds no long-lived `Type` objects or delegates into it.
5. **Resources:** unmanaged Resources survive by Snapshot under the same migration rules as Components; Resources with managed members are discarded and re-created by their initializer (GPU and asset objects they referenced stay alive in the host, since Resources hold handles). No other managed game state survives (statics, per-System state outside Resources and Components reset).
6. **Startup:** Startup Systems do not re-run on reload; a Startup System whose stable name hash did not exist in the previous module runs once after the swap. Shutdown Systems do not run on reload.
7. **Capturing lambda Systems are rejected** by the generator and analyzer, with a diagnostic pointing at Resources. Static non-capturing lambdas are fine.
8. **Edge state:** Entity handles keep index and generation; all Worlds are snapshotted and restored together; previous-Frame Events in the double buffer are dropped (no Command Buffer is pending at a boundary); change-detection stamps reset so every chunk reads as changed once; Fixed Update accumulator, Interpolation Alpha, time, input, window and GPU state are host state and carry over untouched.

*Migration*
9. **Built-in rules**, computed by diffing old and new descriptors: Components matched by stable name hash, fields by name and type; same name and type copies; numeric primitives convert with C# cast semantics; enums convert to or from their underlying integer; same-shape structs convert recursively; vectors and fixed buffers zero-pad or truncate; an unambiguous rename (exactly one removed and one added convertible field in a Component, or exactly one removed and one added Component with identical layout) is inferred; everything else zeroes new or unconvertible fields and drops removed fields and Components (Entities stay alive). Every non-trivial action is logged; rename inference can be turned off in the launcher.
10. **Type-pair converters are the authored hook.** A static `[TypeConverter]` method converts type A to type B wherever a field changes from A to B, in any Component or Resource, including nested structs and per element for arrays and fixed buffers. Two signatures: typed (`static Vec2F Vec2ToVec2F(Vec2 old)`, valid while the old type still exists with an unchanged layout, checked against the Snapshot) and view (`(in OldValue old)` reading by field name, with `[TypeConverter(From = "Vec2")]`, which works after the old type is deleted). A registered converter wins over built-ins for its exact pair and counts as convertible for rename inference. The engine ships prebuilt converters for its own math and handle types through the same mechanism. Converters are dev-only (emitted for dev-launcher builds, trimmed in release), pure functions of the old value, and a converter that throws fails the reload transactionally. Whole-Component converters (split, merge, compute across fields) are not in V1; those cases zero and log. Nothing in the descriptors precludes adding them.

*Workflow and robustness*
11. **The launcher never compiles.** It watches the game's built output and reloads when a debounced new build settles. Building belongs to the developer's tool (IDE, `dotnet watch build`, or a thin CLI wrapper to be scoped by the packaging and tooling work). Manual reload and restart are always available. A change to a source generator requires a restart.
12. **Reload is transactional at a Frame boundary** (before the Fixed Updates): load the new module in a fresh ALC, validate (Component table, hash collisions, schedule cycles), build the new World from a Snapshot of the old, swap, then unload the old module. Any failure before the swap leaves the old module and World running and reports in the dev overlay and console; the old World is destroyed only after the swap succeeds (transient double memory in dev). A failed unload (a leaked reference) is tolerated, counted, and triggers a restart nudge past a small threshold.
13. **The Snapshot is a serializable byte stream** (chunks plus descriptor tables, via the dynamic API). The launcher's "restart" keeps state by default by writing the Snapshot to disk, restarting the process and restoring it; this covers generator changes, engine changes and leaked unloads. It is a dev tool, not the save-game or network snapshot format, though those may reuse the byte-level pieces.
14. **Asset and shader reload is independent of code reload.** A changed file re-imports and the asset store swaps the payload behind the existing handle (Components hold handles, ADR 0002), so no Entity data changes. Shader pipelines are recreated behind their handles. The concrete import and compile mechanics belong to the asset-pipeline and shader-authoring tickets; this ticket fixes only the contract: handles are stable across reload and reload is a dev-launcher feature.

**Design-for and AOT check**
- Shipping builds carry no reload code; no reflection is introduced (module discovery is a generated entry point, field access by name goes through descriptor tables).
- Browser, macOS, mobile and console: reload is not built for them in V1 and nothing in the contract needs JIT or dynamic loading outside the dev launcher.
- ECS: relies on ticket 09's stable name hashes, dense runtime IDs reassigned per module, and the dynamic query API.

**Left to other tickets:** asset import and shader recompile mechanics (asset pipeline, shader authoring); the dev CLI wrapper (packaging and tooling); whole-Component converters and browser HMR (future, not precluded).
