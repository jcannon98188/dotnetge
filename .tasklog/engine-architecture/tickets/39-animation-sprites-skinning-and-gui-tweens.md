---
kind: ticket
title: "Animation: sprites, skinning and GUI tweens"
status: resolved
type: grilling
blocked_by: [34]
created: 2026-12-11
updated: 2026-12-15T00:36:59Z
---

## Question

Decide how animation works, picking up what the V1 Renderers deferred (ADRs 0010 and 0012).

Questions to settle:
- Sprite animation (flipbook and clip playback) and mesh skinning: Components, Systems, assets, and whether they live in the Renderer packages or a separate animation package.
- A general animation model (clips, curves, state machines or not) versus built-in cases only, and how it drives the GUI's built-in tweens.
- Fixed versus variable update, interpolation (ADR 0011), Snapshots, replication and Prediction.
- Skinning on the GPU and the Backend features it needs.
- How animation data is baked (the content formats ticket) and reloaded.

## Comments

From the content formats decision (ADR 0023): glTF clips and skins are baked as plain data sub-assets, and Aseprite frame tags are kept as plain data on imported Sprites. This ticket decides how animation consumes them and how Sprite animation, skinning and GUI tweens are driven.

## Answer

Animation is an optional package (ADR 0028) built on a shared sampling library that the GUI also uses, with three built-in drivers (Sprite Animator, Skeletal Animator, GUI tweens) and no animation of arbitrary Component fields. It is cosmetic: it runs in the Update Phase by variable time under the Time Service's pause and scale, state is ordinary Components carried by Snapshots and Reload, and it is never replicated or predicted. A skeleton is one Entity whose Animator holds a fixed number of Animation Slots (clip, time, speed, weight, joint mask, additive flag) with crossfade helpers and no state-machine asset; joints are a derived per-World Pose cache, with Sockets attaching Entities to Joints and drawn from the interpolated root. Skinning is CPU pose, storage-buffer Skin Palette and vertex-stage linear-blend skinning with four influences, shared by main and shadow passes; Morph Targets and IK (two-bone, CCD with limits, look-at, chains declared in the Skeleton's `.import`, constraints as Entities) are in V1. Sprite Clips come from Aseprite tags, `.spriteclip` or C#; GUI style transitions and a `Tween` Component run on unscaled time; Animation Events are baked markers; root motion is `keep | extract` with an exposed Root Delta the engine never applies. The shared rendering foundation owns the `Sprite`, `SkinnedMesh` and `MorphWeights` Components and the Skin Palette contract so Animation never depends on a Renderer. Clips bind to Skeletons by joint-name hash, with no retargeting. Details in ADR 0028, with ADRs 0010, 0011, 0012 and 0023 amended and 15 terms added to GLOSSARY.md.
