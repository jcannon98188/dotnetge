# Components are unmanaged structs stored in archetype chunks of raw memory

Every Component is an `unmanaged` struct, and a World stores Entities with the same set of Components together in archetypes, whose data lives in fixed-size chunks of raw memory behind one non-generic `Chunk` type with one column per Component. Managed or heavy data (textures, strings, collections) lives in Services, Resources or asset stores, and a Component refers to it by a small handle; interned-string and fixed-buffer helpers ship in V1 so authors can still keep names and small arrays on an Entity. We chose this because NativeAOT and Mono WASM both pay for every generic instantiation and every reflection-reachable type, because plain-bytes chunks make snapshots, netcode, saves and hot-reload re-layout a `memcpy`, and because the GC never has to scan Component data. Authors used to putting a `string` or `List<T>` on an Entity will not be able to, and structural changes (adding or removing a Component) move the Entity between archetypes, which Command Buffers absorb.

## Considered Options

- **Allow managed Components**: friendlier, but chunks stop being byte-copyable, the GC scans component data, and storage needs per-type generic machinery.
- **Typed managed arrays (`T[]`) per column**: simpler to write, but multiplies generic instantiations and keeps the heap busy.
- **Sparse-set storage (EnTT style)**: cheap add and remove, but slower multi-Component iteration. Not built in V1; nothing in the layout precludes it for specific high-churn Components later.
- **Adopt an existing .NET ECS (Arch, Friflo, DefaultEcs)**: none is built around source-generated injection, per-Phase schedules and the AOT and Mono WASM constraints.
