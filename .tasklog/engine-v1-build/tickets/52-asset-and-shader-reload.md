---
kind: ticket
title: Asset and shader reload
status: resolved
blocked_by: [11, 18, 51]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T05:46:16Z
---

## Question

Parent spec: `engine-architecture/spec` (ADR 0004).

**What to build:** Independent reload of assets and shaders in the dev launcher behind stable handles, without reloading the Game Module.

**Acceptance criteria**
- [ ] Changing a texture or shader source updates the running Game and handles stay valid.
- [ ] A shader compile error is reported and the previous shader stays active.

## Answer

Implemented and merged into integration/engine-v1-build as 3ae587a. `.\build.cmd ci` exits 0. Asset and shader reload: a texture or shader change reaches the running Game, the same AssetRef<T> stays valid and Ready, and a Frame sees the old assets or the new ones, never a mix (ContentReloadTests plus 13 new Content Cases in AssetReloadCases, including a randomized comparison against a service mounted fresh on the new content). A shader that fails to compile is reported with file, line and WGSL code and the previous shader stays behind the reference; the rest of the folder still reloads and a fix loads the new shader. Built: internal AssetService.Reload with new [unstable] public API in Core (IsReloading, GetReloadFailure, AssetEvent.Reload); shader asset, loader and format in Graphics; launcher `--content <folder>` (.png texture, .wgsl shader, .set asset set). Content suite 75 Cases, Graphics.Startup 21. Unverified or not done: the launcher was never run live with `--content` or a window (tests only; the watcher is tested only for reporting a save once); the launcher does not read dependencies between files in the folder; the engine has no runtime texture loader (tests use their own); adding or removing an asset is a catalog change and still needs the Game Module rebuilt; the renderer's Shader Module creation is callbacks only.
