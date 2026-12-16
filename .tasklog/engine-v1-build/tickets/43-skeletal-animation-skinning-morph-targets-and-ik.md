---
kind: ticket
title: Skeletal animation, skinning, morph targets and IK
status: resolved
blocked_by: [24, 42]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T16:01:13Z
---

## Question

Parent spec: `engine-architecture/spec` (ADR 0015).

**What to build:** The Animator, the Pose cache with Sockets, palette skinning, morph targets and IK.

**Acceptance criteria**
- [ ] Poses match a reference over a sample skeleton and clips.
- [ ] Skinned and morphed image tests match goldens on software adapters.
- [ ] IK solutions satisfy their constraints within named tolerances.

## Answer

Implemented on integration/engine-v1-build, merged as 2328210 (clean). Full `.\build.cmd ci` on the merged tip exited 0 on the first run. Skeletal animation, skinning, morph targets and IK: Pose Cases compare against a reference over a sample skeleton and clips; IK Cases check each solution's constraints within the named tolerances in `tolerances.json`; skinned and morphed image Cases (`skinned`, `skinned-shadow`) have goldens recorded on lavapipe (WSL Ubuntu) that also pass on the RTX 2060 SUPER within the existing tolerances. Animation 83, Graphics.Startup 65 and Renderer3D 53 Cases ran with 0 skipped on CoreCLR, NativeAOT and Mono WASM; Images.Vulkan ran 60 with 0 skipped. Culling, the shadow-map fit and blended-draw depth use `MeshBatcher.LocalBounds` (new in the Renderer3D public API), with `SkinAsset.UsedJoints` and `MorphReach`. The change fragment is `changes/0043-skeletal-animation-skinning-morph-and-ik.md`.

Carry-over and unverified:
- WARP skinned renders are not checked.
- There is no glTF skin or animation importer.
- There are no skeletal Animation Events or root motion.
- The skinned shaders are optional extra modules on the `MeshRenderer` constructor.
- Browser lane skipped on this machine (no wasm-tools workload).
