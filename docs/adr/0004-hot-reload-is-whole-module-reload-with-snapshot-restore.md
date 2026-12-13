# Hot reload replaces the whole Game Module and restores World state from a Snapshot

During development, a desktop dev launcher watches the built game assembly and, at a Frame boundary, loads the new Game Module into a fresh collectible `AssemblyLoadContext`, rebuilds every World from a Snapshot of the old ones, swaps, and unloads the old module. The stable host (engine, Platform Layer, Game, Services, World storage) stays in the default load context. We chose this over `MetadataUpdater` delta edits driven by `dotnet watch` because deltas cannot express the edits an ECS game makes most (adding a field to a Component struct, changing a System's parameters), depend on Roslyn's non-public delta generator, and are buggy when combined with collectible contexts. Whole-module reload needs no edit restrictions and works because unmanaged Components in raw chunks (ADR 0002) are cheap to snapshot and re-layout. Authors lose game-owned managed state (statics, capturing lambdas, Resources with managed members) on every Reload, and reload exists only in the dev launcher: shipping builds link the Game Module statically with no reload code, so NativeAOT and trimming are unaffected. V1 is desktop only; the Snapshot is a byte-level format so a later browser mechanism is not precluded.

## Considered Options

- **Delta edits via `MetadataUpdater` and `dotnet watch`**: keeps the heap and statics alive and needs no snapshot, but type-shape and signature changes are rude edits needing a restart, and the delta generator is not a public API.
- **Both mechanisms, deltas for body edits and reload for the rest**: preserves more state on small edits, but doubles the surface and hits open runtime bugs when combined (dotnet/runtime #136199, #138256).
- **Process restart only**: simplest, but loses World state unless it is serialised, and is slow for the edit loop.

## Consequences

- Component field changes migrate by diffing descriptors: built-in conversions and unambiguous rename inference, plus dev-only type-pair converters the author may supply. Whole-Component converters are not in V1.
- Reload is transactional: a failure before the swap leaves the running game untouched.
