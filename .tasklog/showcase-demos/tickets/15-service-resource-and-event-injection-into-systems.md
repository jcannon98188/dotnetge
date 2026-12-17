---
kind: ticket
title: Service, Resource and Event injection into Systems
status: resolved
tags: [ready-for-agent, gap]
created: 2026-12-17
updated: 2026-12-17T01:29:56Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` ticket 05 ("Deferred: Services, Resources, Events"). ADRs 0003 (parameters are injected by source-generated code), 0013, 0018, 0031.

**What to build:** A `[System]` method cannot take a Service today (`DNGECO011`), and Core has no Resource or Event types. Games write the Systems that need a Service by hand as `SystemDescriptor`s that close over it, which makes them Exclusive Systems that cannot run in parallel (`docs/engine/ecs.md`, "What a System cannot take yet"). Build the three missing facilities:
- **Services:** the generator injects a Service parameter, declared in the System's access so the scheduler can order and parallelise it correctly. Decide and record how a Service declares whether it is read-only or exclusive per System.
- **Resources:** a World-held singleton value with declared read/write access, captured by Snapshots and the World hash, and a sweep root for the Text Store (`ecs.md`, "Text Store").
- **Events:** typed Events sent by one System and read by others, with deterministic ordering that matches serial execution, cleared on a documented schedule, and captured by Snapshots where they cross a tick.

Then move Input Action State into a Resource (ADR 0031: Snapshots, Recordings and Prediction re-runs capture it) and convert the hand-written Crate Dash Systems and the Renderer, GUI, physics and Net System factories that can be generated to use injection. Audio's polling and Input's side channel (`engine-v1-build` ticket 45) should be replaced where the new facilities fit.

**Acceptance criteria**
- [ ] The generator injects Services, Resources and Events; the generated code is covered by golden generated-source tests and new `DNGECO` diagnostics for misuse (unknown Service, conflicting access, Event type that is not unmanaged).
- [ ] The scheduler treats Service, Resource and Event access like Component access: conflicts add dependency edges, independent Systems still form parallel batches, and the Equivalence Harness shows identical World bytes under serial, shuffled and parallel executors with random Systems that use all three.
- [ ] Resources and in-flight Events are in Snapshots and the World hash; a Snapshot/Restore Case and a Recording Case prove it.
- [ ] Input Action State is a Resource and a recorded input regression changes the World-hash checkpoint (a Case that fails on the old behaviour).
- [ ] Crate Dash's hand-written descriptors that only needed a Service are generated Systems; Crate Dash's Recording and goldens are unchanged, or each change has a recorded reason.
- [ ] Runs on CoreCLR, NativeAOT and Mono WASM like the rest of Core.
- [ ] `docs/engine/ecs.md` "What a System cannot take yet" is replaced by the real behaviour, and any ADR 0003 deviation is recorded as an amendment.

## Answer

Fast-forward merged to main as e740697; `.\build.cmd ci` with DOTNETGE_REQUIRE_D3D12=1 exited 0 on that exact tree (main had not moved, so no re-run after the merge). The generator injects Services, Resources and Events into `[System]` methods, with golden generator tests and diagnostics DNGECO011 (message updated), 020, 021, 022 and 023; DNGECO025 is raised when a Schedule is built. The scheduler orders the three kinds like Component access, and the Equivalence Harness runs random Systems using all three under the serial, shuffled and parallel executors. Resources and in-flight Events are in Snapshots and the World hash (Core Snapshot/Restore Cases; `StoreRecordingCases` cover a replaying Recording, one that fails when a sender is removed, and one that starts from a Snapshot). Input Action State is part of every Snapshot and hash; two `ActionStateResourceCases` fail with the attach step disabled. Design decisions are in the new ADR 0034 (it amends ADRs 0003, 0013, 0018 and 0031; numbered 0034 because 0032 and 0033 were taken): a System shares a Service with `in S` and takes it exclusively with `ref S`, `S?` makes it optional; Resources and Events are unmanaged structs; two senders of one Event type conflict, a sender and a reader conflict, two readers do not; an Event stays readable until the end of the Frame after the one it was sent in, with a cursor per reader System; Resource and Event state is an optional trailing Snapshot section so Worlds without any keep their old bytes. Docs updated: `ecs.md`, README, `services.md`, `writing-a-game.md`, `glossary-pointers.md`; change fragment, Core PublicAPI and `eng/case-counts.json` (Core 156, Input 76, Recordings 20). NOT done or unverified: only part of AC5. The Crate Dash audio cues are now generated Systems (`CrateCues.Detect` and `Play`), but three hand-written descriptors needed host state and stay hand-written (`Host.Input`, `Host.Control` and the two HUD Systems), and `Gui.Systems()` and the other engine System factories (Renderers, physics, Net) are not converted because they close over their Service and run exclusively, and converting them would change parallelism. The Crate Dash `.dnrec` was re-recorded because Action State and `CueState` are now hashed; no other Recording changed. NativeAOT and Mono WASM were not run separately and the implementer could not confirm from the CI log that those lanes built the new code (they are part of `ci`, but this is unconfirmed). A Reload that changes a Resource's layout is not migrated (`SnapshotMigrator` copies the trailing section as it is, and restore throws a clear error on a size mismatch). Audio polling and Input's side channel from engine-v1-build ticket 45 were not replaced beyond the Crate Dash cues.
