---
kind: ticket
title: Content Packs, bake and async loader
status: resolved
blocked_by: [6]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T19:33:51Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0017, 0023, 0033).

**What to build:** Asset Ids and typed asset references, the read-only Content Area, baking of Content Packs per Target Profile, and the budgeted asynchronous loader with refcounted Asset Sets.

**Acceptance criteria**
- [ ] Re-baking the same inputs is byte-identical.
- [ ] Bake-then-load round trips preserve content.
- [ ] Asset Sets match a naive reference model under random load/unload sequences.
- [ ] A wrong asset type is a compile error and references survive rebuilds.
- [ ] No automatic eviction occurs under a `MemoryWarning`.

## Answer

Merged into integration/engine-v1-build (9a65b56). Content bake (byte-identical re-bakes, shared build id), AssetId path identity (NFC-stable), AssetRef<T>/AssetSetRef with compile-time type checking via AssetCatalogGenerator (DNGEAS001-004), budgeted async AssetService with Asset Sets verified against a naive model, no eviction on Memory Warning, DirectoryContentArea/MemoryContentArea; 39 Content Cases on CoreCLR/NativeAOT/WASM. Not done: MSBuild bake task, bake cache keys, non-None codecs, wall-clock budgets, boot Set auto-load, nested fragments. Content Area is supplied via GameOptions.ContentArea (IPlatformLayer has no Content capability).
