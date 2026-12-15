---
kind: ticket
title: Scenes
status: resolved
blocked_by: [5, 11]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T23:04:46Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0017, 0021).

**What to build:** The Scene text syntax, baking after the C# compile, spawning through the Command Buffer, nested Scene overrides, and server-only Network Ids.

**Acceptance criteria**
- [ ] A Scene bakes and spawns the expected Entities and Components in a headless Game.
- [ ] Nested overrides apply as specified.
- [ ] A Scene referencing a missing Component type fails the bake with a named diagnostic.
- [ ] Scene bake is byte-identical across re-bakes.

## Answer

Merged into integration/engine-v1-build (6521133); build.cmd ci exit 0. Scenes: DotNetGE.Scenes.Cases suite (Host + Host.Wasm), 49 Cases pass on CoreCLR, NativeAOT and Mono WASM. Covers (a) bake and spawn in a headless Game, (b) nested overrides (multi-level paths, outer wins, spawn overrides last), (c) missing Component type fails the bake with DNGESC002 (each problem has its own DNGESC code), (d) byte-identical re-bake across runs, text form and C# builder; plus the Server-only Network Id hook (a Client refuses it). Not done: real Network Ids (only INetworkIdAssigner hook; no Net package yet), MSBuild/ContentBaker Scene importer (SceneBaker is an API; Cases bake in code), Transform spawn option (no Transform Component exists), dev-launcher descriptor-diff migration; nothing verified on real devices or non-Windows hosts.
