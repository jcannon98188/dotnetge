# An archetype keeps the one chunk it emptied last as a zeroed spare, and a block on the World's free list is always all zero

The World stores Entities in 16 KB chunks (ADR 0002). An archetype that Entities pass through briefly (the one between `Create` and the last `Add` of a replacement, or the one a spawned Entity occupies until it is retired) empties its only chunk and fills it again many times a frame. The first frame-time baseline (ADR 0027) showed the cost: each emptying returned the chunk's block to the World and dropped the Chunk object, and each refilling allocated a new Chunk object (the object and its Change Version array) and cleared a whole 16 KB block that was already zero. A replacement did this three times, which was 240 bytes of garbage and about 48 KB of memory clearing per replaced Entity, and made the `ecs` scene allocate 24 KB to 960 KB a frame and spend most of its time in memset.

An archetype now keeps one spare chunk. When `RemoveRow` empties the last chunk it takes it out of the archetype's chunk list and, if the archetype has no spare, keeps it as the spare; otherwise the block goes back to the World's free list. When `AppendRow` needs a new chunk it takes the spare if there is one, so a chunk that empties and refills allocates nothing and clears nothing. At most one chunk of 16 KB is held back per archetype, and `World.Dispose` frees it.

Two invariants make this safe, and the Cases pin both:

- **A block that is not in use is all zero.** `RemoveRow` already clears a row it vacates (an unused row is zero, which the Snapshot format and the Equivalence Harness rely on), so a chunk that has just emptied is entirely zero. A block returned to the free list is therefore zero, and `RentBlock` no longer clears a block it takes from the free list. Only memory fresh from the allocator is cleared. The one place a block goes to the free list is `RemoveRow`; if another is ever added it must clear the block first.
- **The spare is invisible.** It is not in `Archetype.Chunks`, so no query, Snapshot, World hash or Recording sees it, and `ChunkCount` and `EntityCount` do not count it. Its Change Versions are stale until it is reused, and `AppendRow` stamps every column with the current version when it takes a chunk, as it does for a new one, so a `Changed` filter sees what it saw before.

Nothing observable changes: chunk bytes, Change Versions and Snapshot bytes are the same as with a new chunk each time, which is why no Snapshot, hash or Recording was re-recorded. The cost is that an archetype that has ever held an Entity keeps up to 16 KB until the World is disposed, which is what a chunk of a non-empty archetype costs anyway.

Two smaller changes came with it, both internal: an archetype remembers the last Component it added and the last it removed with the archetype each led to, so a repeated structural change skips the World's Component lookup (a gain of about 8 percent on a bare structural loop, inside the noise of the frame-level scenes), and `SystemBatch` walks a System's read and write Components as arrays by index, because a `foreach` over a read-only list allocates an enumerator per System per frame in an unoptimised build, which the zero-allocation Case would catch. Applying a Create and its Adds as one archetype move would remove most of what is left of a replacement, but it changes how many Change Versions a replacement consumes and so what a Recording sees, so it is not part of this decision.

## Considered Options

- **Keep returning an emptied chunk's block to the World and dropping the Chunk object** (what the World did): every refill allocated a new Chunk object and its Change Version array and cleared a 16 KB block that was already zero, which is the cost the first frame-time baseline showed.
- **Keep one spare chunk per archetype**: chosen. It allocates and clears nothing when a chunk empties and refills, and holds back at most one 16 KB chunk per archetype.
- **Apply a Create and its Adds as one archetype move**: it would remove most of what is left of a replacement (about 185 ns), but it changes how many Change Versions a replacement uses and so what a Recording of a `Changed` filter sees. It needs its own decision and is not part of this one.
- **Two further changes tried and not kept**, as inside the noise: a reference scan in the Command Buffer's descriptor-slot lookup, and a manual loop instead of `Array.Fill` for the Change Versions (both listed in `docs/engine/performance.md`).

## Consequences

- The `ecs` scene allocates nothing in a Frame that replaces Entities (it was 24 KB, 240 KB and 960 KB at 10,000, 100,000 and 400,000 Entities), and its median went from 0.108 to 0.046 ms, 1.20 to 0.480 ms and 4.97 to 2.48 ms. These were taken under load on a shared machine; the ranges of the alternating runs do not overlap. A Case holds the zero allocation, also unoptimised, and the `ecs` budget was removed from `eng/frame-bench.json` so the default of zero applies.
- The free-list invariant is now load-bearing: `RemoveRow` is the only place a block goes to the free list, and anything that adds another must clear the block first, because `RentBlock` no longer does. A Case checks that a reused chunk is zero past its used rows.
- An archetype that has ever held an Entity keeps up to 16 KB until the World is disposed, which is what a chunk of a non-empty archetype costs anyway.
- Nothing observable changed: no Snapshot, World hash or Recording was re-recorded, and the Equivalence Harness passes unchanged.
- The one-entry add and remove edge cache that came with it is marginal (about 8 percent on a bare structural loop and nothing at frame level) and can be removed; it was kept.
