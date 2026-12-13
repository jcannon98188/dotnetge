---
kind: ticket
title: .NET hot reload mechanics and limits
status: resolved
type: research
created: 2026-12-11
updated: 2026-12-11T02:07:59Z
---

## Question

How does .NET hot reload actually work in .NET 11 and what are its limits? Cover MetadataUpdater / EnC (supported edits, unsupported rude edits such as type-shape changes), collectible AssemblyLoadContext reload as an alternative, dotnet watch, how a custom host can drive either, interaction with source generators (regeneration on edit), and status for browser-wasm. Note what state could plausibly survive a reload. Primary sources only (dotnet/runtime, dotnet/sdk docs and issues). Facts only.

## Answer

Detail: branch `research/dotnet-hot-reload`, file `docs/research/05-dotnet-hot-reload.md` (researched 2026-12-10 against .NET 11 GA, runtime tag v11.0.0 and main).

Key facts and constraints:
- Mechanism: public `MetadataUpdater.ApplyUpdate(Assembly, metadataDelta, ilDelta, pdbDelta)` plus `IsSupported`. Needs CoreCLR+JIT, unoptimized assemblies, and `DOTNET_MODIFIABLE_ASSEMBLIES=debug` (or a debugger). System, Reflection.Emit and optimized assemblies are never EnC-capable. NativeAOT: `IsSupported` is hard `false`, `ApplyUpdate` throws. VS docs list trimming and R2R in the Debug profile as unsupported.
- Semantics: running frames keep old IL, new calls use new IL; heap, statics and threads survive a supported edit (process not restarted). CoreCLR capability string: Baseline, AddMethodToExistingType, AddStaticField/AddInstanceField, NewTypeDefinition, ChangeCustomAttributes, UpdateParameters, Generic* variants, AddFieldRva (no AddExplicitInterfaceImplementation). In .NET 11 EnC is implemented via runtime code versioning (PR #130159).
- Edits: body edits, add members/types/lambdas, async/iterators, generics, non-field delete/rename supported. Rude edits (restart): interface changes, adding abstract/virtual/override, base type/type parameter changes, enum member edits, adding to explicit/sequential-layout types, active-statement edits, static locals, etc. Roslyn's EnC-Supported-Edits.md was last committed 2024-05; RudeEditKind.cs is the live source.
- `dotnet watch`: Roslyn computes deltas, a startup-hook agent (DOTNET_STARTUP_HOOKS) applies them over named pipe (desktop), WebSocket (mobile) or JSON/WebSocket (Blazor WASM); rude edit means prompt or auto-restart; also `MetadataUpdateHandler` (ClearCache/UpdateApplication) callbacks, reflection-based, dev-time only. .NET 11 adds Aspire integration and crash recovery.
- Custom host: runtime half is a small public API, but the Roslyn delta generator (`Microsoft.CodeAnalysis.ExternalAccess.HotReload`) is InternalsVisibleTo-gated to dotnet-watch and hotreload-utils only. SDK Agent/Client ship as source packages (unverified whether on nuget.org or stable). dotnet/hotreload-utils is described as testing utilities.
- Collectible ALC alternative: whole-assembly reload, no edit restrictions, but unload is cooperative and blocked by any outside strong reference, running frames, strong GCHandles or threads. R2R code is ignored in collectible ALCs. All state of ALC-owned types dies; only shared-contract types (loaded in Default), serialized data or native memory can cross. Type identity differs per ALC.
- Combining them is currently buggy: dotnet/runtime #136199 (added static field in collectible ALC reads/writes the wrong address) and #138256 (code-versioning assert) are both open.
- Source generators: Roslyn EnC treats generated documents as first-class and diffs them each edit (assumes deterministic generators); open issues #86639, #86062, #86045. Generated code obeys the same rude-edit rules. Editing the generator assembly itself is not shown to be handled (unverified).
- Browser WASM: .NET 11 defaults to Mono; Blazor WASM hot reload works (SDK agent, JSON over authenticated WebSocket). CoreCLR-on-WASM targets .NET 12 as default; debugger-free hot reload on it merged 2026-10-26 (#135496), Debug only validated. NativeAOT WASM has no hot reload. Apple platforms run non-precompiled code in the CoreCLR interpreter; mobile hot reload exists via dotnet watch (MAUI incremental XAML hot reload still preview).
