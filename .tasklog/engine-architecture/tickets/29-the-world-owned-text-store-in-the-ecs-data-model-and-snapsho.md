---
kind: ticket
title: The World-owned text store in the ECS data model and Snapshot
status: resolved
type: grilling
created: 2026-12-11
updated: 2026-12-13T14:44:17Z
---

## Question

Decide how the ECS data model and Snapshot format support the World-owned text store and its spans (ADRs 0002, 0004, 0012, 0015). Text is a handle-addressed managed store that the Snapshot serialises; Text Layouts are derived and never snapshotted. This is a requirement on core storage that the GUI and text ADRs left open.

Questions to settle:
- The shape of the store and its handle type, who owns it per World, and how an unmanaged Component refers to text.
- How the Snapshot serialises it, and how Reload migrates it (ADR 0004).
- Its interplay with Change Versions and Prediction rewind (ADR 0013), and with replication (ADR 0005).
- Whether the same mechanism is the general rule for all managed data behind handles (ADR 0002), so text is not a special case, or whether text needs its own.
- Lifetime: how entries are freed when Entities are destroyed or a World is restored.

## Answer

Managed data a Component needs to refer to lives in a World-owned, kind-generic store of immutable values; V1 ships one kind, text with its spans (the Text Store). Core call recorded in ADR 0018; vocabulary (Text Store, Text Handle) in GLOSSARY.md.

- **Scope:** the mechanism is kind-generic (handle, lifetime, Snapshot and replication story reusable by a later kind such as `Buffer<T>`); V1 ships only text. Arbitrary managed objects are excluded and stay in Resources and Services, lost on Reload (ADR 0004). Interned strings (ADR 0002) are a separate, Game-wide, hash-identified mechanism.
- **Values and handle:** values are immutable; an edit creates a new value and writes a new `TextHandle` into the Component, so text changes are ordinary Component writes seen by Change Versions, delta Replication and the layout cache. `TextHandle` is an unmanaged 64-bit World-local value (32-bit index, 32-bit generation, `default` = none), never sent over the network.
- **Lifetime:** no explicit free. A count-triggered reachability sweep at a Frame boundary (Command Buffers drained) marks handles in Component columns, unmanaged Resources, pending Events and Command Buffers via generated descriptors, frees the rest and bumps generations. Entity clone is a plain copy sharing an immutable value. Handles held only in Services or managed state are not roots.
- **Scheduler:** the Text Store is an injected parameter with whole-store read or write access; a creating System excludes all others touching the store, so slot allocation follows serial order and handle bits are identical across executors (ADR 0003).
- **Prediction (ADR 0013):** V1 generator rejects a Prediction Set System that writes a `TextHandle` field or writes the Text Store; predicted Entities may carry text and the Server's replicated text overwrites on reconcile.
- **Snapshot and Reload (ADR 0004):** one Snapshot section beside the chunk data holding each live slot (index, generation, kind id, versioned payload) plus free slots' generations, restored slot for slot so Component bytes need no fix-up; spans hold plain data only, so Reload migrates nothing in the store and `TextHandle` is an opaque pass-through in descriptor diffs. Text Layouts are never snapshotted.
- **Replication (ADR 0005):** a `[Replicated]` `TextHandle` field replicates by value (text and spans), the client creating a value in its own store; deltas compare content against the Connection's baseline. Scenes store text inline and spawning creates fresh values.

Left to later work: the text encoding inside payloads (text package internals), the GUI text input's mutable editing buffer (ticket "GUI text input editing model"), further store kinds, text deduplication, and rewinding text in a Prediction Set.
