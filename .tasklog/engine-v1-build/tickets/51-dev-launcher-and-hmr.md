---
kind: ticket
title: Dev launcher and HMR
status: resolved
blocked_by: [7, 13]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T03:30:55Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0004, 0033).

**What to build:** The desktop dev launcher with whole-Game-Module reload in a collectible AssemblyLoadContext, Snapshot restore, and authored converters for changed Component layouts. The launcher is the only place `AssemblyLoadContext` is allowed.

**Acceptance criteria**
- [ ] Editing a System reloads the module and continues from the Snapshot at the same Frame.
- [ ] A same-module Reload at Frame N continues identically to an uninterrupted run (Equivalence Harness).
- [ ] The banned-API check allows `AssemblyLoadContext` only in the dev launcher.

## Answer

Implemented and merged into integration/engine-v1-build as 6d96fdb. `.\build.cmd ci` exits 0. Dev launcher (tools/DevLauncher) with AssemblyLoadContext reload, state-preserving HMR (System edits reload and continue at the same Frame; same-module Reload at Frame N matches an uninterrupted run by Snapshot bytes), component migration (added/removed/renamed/retyped fields, authored [ComponentConverter], dropped Components), failed Reloads keep the old build, old build unloaded, file watcher. New repo check DNGE0008 restricts DotNetGEAllowAssemblyLoadContext to the dev launcher. Core gains public [unstable] ComponentConverterAttribute/ComponentConversion (PublicAPI + changes/0051). 14 tests pass. Unverified or not done: no real-window run (test gated on DOTNETGE_REAL_WINDOW=1) and the launcher's own command line was not run standalone; single-World only; Input Action catalogs, Resources and out-of-World System state are lost on Reload; Scene Assets loaded before Reload keep the old Component catalog; [Changed<T>] Systems see all chunks changed on the first Frame after Reload; equivalence checked by Snapshot bytes in MSTest, not via the Core.Cases harness, so no new Case suites.
