---
kind: ticket
title: Render foundation and 2D Renderer
status: resolved
blocked_by: [11, 20]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T07:10:17Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0010, 0011, 0020).

**What to build:** The render foundation (Transform family with interpolation between Fixed Updates, a camera) and the 2D Renderer: sprite batcher, PNG import and the atlas packer.

**Acceptance criteria**
- [ ] Image tests on software adapters match goldens within named tolerances for a sprite scene.
- [ ] Renderer logic on the null Backend is tested by its recorded command stream.
- [ ] Transform interpolation matches a reference for random inputs.

## Answer

Merged to integration/engine-v1-build as e6c7ae4 (plus dd123e7, which pins `src/Renderer2D/SpriteShader.cs` to LF in `.gitattributes`: its public raw-string `Wgsl` const embedded CRLF on CRLF checkouts and broke DNGE0301/0302 against the PublicAPI baseline). `.\build.cmd ci` exit 0 after that fix. Renderer2D: sprite scene golden `goldens/sprites.png` recorded on lavapipe with named tolerances and reasons, 4 sprite Cases pass on lavapipe and on the RTX 2060 SUPER, 3 further image Cases (placement/mirroring, blending, second camera) probe hand-computed texels; 33 Renderer2D Cases on the null Backend's recorded command stream (batching and renderer checked for sensitivity by deliberate breakage); Transform interpolation Cases (Core 128). Unverified or not done: BC-compressed atlas pages (the RHI has no BC formats, tests use uncompressed atlases); the RHI has no viewport or scissor (camera viewport is a projection remap plus fragment discard, and a partial-viewport camera does not clear); engine shaders are not precompiled (caller supplies the module, WGSL exposed as `SpriteShader.Wgsl`); 9-slice borders are data only, no Y-sort, no camera render-target asset; the Renderer2D Wasm host was not run locally; Tint and font Oracle Cases skipped locally; the RTX-vs-lavapipe pixel difference is not recorded as a number.
