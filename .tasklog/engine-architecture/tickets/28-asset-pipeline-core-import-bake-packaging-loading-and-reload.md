---
kind: ticket
title: "Asset pipeline core: import, bake, packaging, loading and reload"
status: resolved
type: grilling
created: 2026-12-11
updated: 2026-12-13T14:36:35Z
---

## Question

Decide the core of the asset pipeline, independent of any one content format (ADRs 0004, 0006, 0009).

Questions to settle:
- The build-time model: how source assets are imported and baked (managed MSBuild task, incremental, generated serialisers via source generators, no reflection), asset identity and versioning, and dependency tracking between assets.
- The packaged form and the loading paths per platform: files on desktop, fetch and streaming in the browser, the browser's roughly 512 MB linear-memory budget with bulk payloads streamed to the GPU and released (ADR 0006), and how the headless layer and tests load.
- The asset Service API: stable handles, synchronous versus asynchronous loading, unloading and lifetime, and how this reaches a Game Module that reloads (ADR 0004).
- Asset reload in the dev launcher behind stable handles, for assets, shaders and any other baked data.
- GPU upload staging (ADR 0008's copy-based uploads) and how it paces against the Graphics Service.
- Packaging and loading of Shader Modules per Backend, including only the formats the launcher's Backends need (ADR 0009).

Out of scope here: the individual content formats (Scenes, sprites, tilemaps, meshes, materials, Emitter Definitions, GUI assets) and text assets, which are their own tickets.

## Answer

Decided over five grilling rounds (Q1 to Q19), all accepted; full record in ADR 0017.

- **Identity**: Asset Id = 64-bit hash of the normalised path (forward slashes, NFC, case preserved, full file name with extension, rooted at the content folder or a package namespace). Build errors on case-only differences, invalid paths and collisions. Code names Assets only through a source-generated catalog; Components, Scenes, Snapshots and Replication hold a typed `AssetRef<T>` that is just the Asset Id.
- **Build**: convention glob over the content folder; plain-text sidecars for import settings only. Importers run in the MSBuild task and are exempt from no-reflection (never shipped); runtime loaders and serialisers are source-generated. Bake keys hash source, settings, importer version, Target Profile and the baked outputs of data dependencies; reference dependencies never invalidate.
- **Packaging**: Content Packs per Target Profile, indexed and range-readable, split so the browser starts from a boot pack; loose baked cache in dev. Packages ship pre-baked content for all profiles, merged and filtered by the game build with no pruning. Shader Modules are pack entries keyed (Shader, variant, format), no reflection shipped. Build id (excludes Target Profile) checked at start-up and in the networking handshake; no patching, DLC or mods in V1.
- **Loading**: separate read-only async Content Area on the Platform Layer; no synchronous load anywhere. Non-blocking idempotent Load, queryable state, TryGet, completion Events in every World, all published at one point at the start of each Frame. Explicit refcounted Load/Unload on refs and Asset Sets (text files; drive pack layout; launcher-named boot Set); no auto-eviction in V1. Budgeted read, decode, upload pipeline; bulk payloads released after upload; Graphics Service owns the upload budget.
- **Reload**: dev watcher rebakes in-process and swaps behind the same Asset Id at a Frame boundary, transactionally; catalog changes trigger Game Module Reload; Game Module-typed Assets are re-decoded after Reload, engine-typed Assets untouched.
- **Tests**: headless offers a real-packs source and an in-memory virtual source, advancing on the virtual clock.

Edits: ADR 0017 added; ADR 0005 (handshake compares build id) and ADR 0016 (Content Area is separate) amended; GLOSSARY.md gained Asset, Asset Id, Asset Reference, Asset Set, Build Id, Target Profile, Content Pack, Content Area.
