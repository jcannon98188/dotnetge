---
kind: ticket
title: BC texture baking
status: resolved
blocked_by: [11]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T23:34:00Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0023, 0033).

**What to build:** A managed BC texture encoder in the bake, with `TextureCompression` as an open set (BC, ASTC, ETC2, None) and exactly one block format per Target Profile (no dual bake). ASTC and ETC2 encoders are deferred.

**Acceptance criteria**
- [ ] BC output is byte-identical across re-bakes and decodes within a named PSNR/error tolerance of the source.
- [ ] A Target Profile selecting an unimplemented format fails the bake with a named diagnostic.

## Answer

Merged into integration/engine-v1-build (6dac27a); build.cmd ci exit 0. BC texture baking in tools/Content.Build: open TextureCompression setting (BC, ASTC, ETC2, None; default BC) on BakeRequest/ImportContext; ASTC/ETC2 fail the bake with DNGEBK011 (unknown name DNGEBK012); managed deterministic BcEncoder for BC7 (mode 6), BC5, BC4, BC6H (mode 11); TextureImporter with PNG decoder and mip chain writing BakedTexture, format chosen by usage (Color→BC7, Normal→BC5, SingleChannel→BC4, Hdr→BC6H; None keeps RGBA8). Re-bakes byte-identical; decodes meet PSNR tolerances (BC7 42 dB, BC5 55, BC4 46, BC6H 38 on synthetic images) via an independent reference decoder in the tests. Content suite 39→62 Cases, all pass on CoreCLR, NativeAOT, Mono WASM. Unverified/not done: no GPU or official decoder check of BC7 mode 6 / BC6H mode 11 bit layouts (D3D/WARP oracle check recommended); encoders use a single mode each; HDR path reads 8-bit PNG as linear; no ASTC/ETC2 encoders, .import files, sRGB/normal-aware mip filtering, runtime texture loader, tRNS colour-key for gray/RGB, interlaced PNG (rejected with clear error).
