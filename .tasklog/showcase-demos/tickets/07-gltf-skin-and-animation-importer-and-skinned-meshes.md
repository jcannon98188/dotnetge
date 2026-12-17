---
kind: ticket
title: glTF skin and animation importer and skinned meshes
status: claimed
claimed_by: implementer-07
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-17T22:39:43Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` tickets 24, 43 and 44.

**What to build:** The glTF importer reads meshes and Materials but not skins or animation, and there is no root motion. Import skins (joints, inverse bind matrices, weights) and animation clips into baked assets, drive them through the Animation package, render skinned meshes with GPU skinning, and support root motion. Also honour glTF occlusion textures and sampler wrap modes, which are ignored today.

**Acceptance criteria**
- [ ] A skinned, animated glTF asset bakes and plays; a golden of a posed frame matches on all three Backends.
- [ ] Animation clips sample deterministically and are covered by Snapshot and hash Cases.
- [ ] Root motion is extracted and applied to a Body or Transform in a Case.
- [ ] Occlusion textures and sampler wrap modes are applied and covered by a Case.
- [ ] Skinned meshes work with instancing or are documented as not batched.
