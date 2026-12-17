---
kind: ticket
title: Service, Resource and Event injection into Systems
status: open
tags: [ready-for-agent, gap]
created: 2026-12-17
updated: 2026-12-17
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
