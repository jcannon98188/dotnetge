---
kind: ticket
title: Core scheduler and storage requirements from networking
status: resolved
type: grilling
blocked_by: [15]
created: 2026-12-11
updated: 2026-12-11T06:02:10Z
---

## Question

ADR 0005 (networking) places two requirements on the core that ADRs 0002 and 0003 do not yet describe: (1) per-Component-column change stamps on chunks, bumped from each System's declared write access, and (2) running a named System Set over a range of ticks on a filtered Entity subset (the prediction set) without advancing the Frame or the Game's Services. How does each fit the storage and scheduler design without breaking serial-equivalent execution, parallel execution on desktop, or the browser's single-threaded executor? Decide: the stamp granularity and cost, how a re-run interacts with Command Buffers and sync points, how predicted Entities are snapshotted and restored per tick (and whether that reuses the Snapshot format), and whether ADR 0002/0003 need amending or a new ADR is enough.

## Answer

Core gains Change Versions and re-runnable System Sets, recorded in ADR 0013 (new), with two in-place edits to ADR 0005 and three new GLOSSARY.md terms (Change Version, Exclusive System, Prediction Set). ADRs 0002 and 0003 are extended, not amended.

**Stamps**
- One World-wide 64-bit Change Version counter, advanced once per System in the schedule's serial order, so parallel and single-threaded executors assign identical values.
- A tick-to-version table is filled at the end of each Fixed Update; "changed since tick T" becomes "changed since version V".
- A System bumps, at start, every column it declares write access to in every chunk its write Queries match, whether or not it writes. Read access never bumps. Structural changes at a sync point bump the destination chunk's affected columns.
- Granularity is chunk x column only; per-Entity precision is the replication package's job against per-Connection baselines.
- Cost: one ulong per column per chunk plus one increment per System run.
- A chunk-granular `Changed` Query filter ("written since this System last ran") is public in V1, documented as a conservative hint.

**Re-run**
- An Exclusive System (whole-World access, runs alone), first in the FixedUpdate Phase, calls an injected runner `Run(set, firstTick, lastTick)`.
- The scheduler precompiles each marked Prediction Set into a sub-schedule that keeps the main ordering restricted to its members, with no sync points, on the same executor as the main schedule. Frame, Phase clock and Services do not advance.
- The executor narrows every write Query to `Predicted` Entities; read-only Queries see everything.
- Events and Command Buffers are discarded during a re-run. The set gets a tick-scoped Time value, not the Time Service, and input only as stored Events replayed per tick.
- Re-runs bump Change Versions from the same counter and leave the tick-to-version table alone.

**Rewind**
- Every Component the Prediction Set writes on `Predicted` Entities is saved per tick (derived from declared write access), not just replicated ones. The set's Resource writes are rejected by the generator in V1.
- Replicated Components take the Server's values; the rest are restored from the ring.
- The ring is its own fixed-stride buffer, keyed by Network Id, sharing Component descriptors and byte-copy code with the Snapshot but not its container format. Depth is a setting (about 1 s by default). An authoritative tick older than the ring skips the re-run and snaps to the Server's values.
