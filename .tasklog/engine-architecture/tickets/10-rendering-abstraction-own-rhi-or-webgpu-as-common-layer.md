---
kind: ticket
title: "Rendering abstraction: own RHI or WebGPU as common layer"
status: resolved
type: grilling
blocked_by: [16, 17]
created: 2026-12-11
updated: 2026-12-11T03:57:54Z
---

## Question

What is the graphics abstraction across Vulkan, DX12 and WebGPU? Decide between our own render hardware interface over three backends and treating WebGPU (webgpu.h semantics) as the common layer over native backends, who owns resource lifetime and synchronisation, the bindings approach (owned generated bindings), and where a future Metal backend plugs in. Informed by the WASM, WebGPU, and Vulkan/DX12 binding research tickets.

## Comments

From Browser V1 runtime strategy (ADR 0006): the browser game and its WebGPU rendering run in a Web Worker on an OffscreenCanvas, with a same-thread fallback placement. The browser rendering path must work from a worker, with no DOM access and `[JSImport]` as the only native boundary. The spike "Mono AOT and WebGPU render loop in a Web Worker" is verifying this and is not a blocker.

From Native dependencies and Platform Layer implementation (ADR 0007): the renderer receives only a neutral Surface description (kind, native handles, pixel size, display scale) and never SDL3 types. Vulkan and D3D12 bindings are our own generated ones (`vk.xml`, DirectX-Headers `d3d12.h`; DXGI hand-written), so any option that links Dawn or wgpu-native as a native dependency needs its own recorded exception. Whether a headless Game gets a null or software graphics Service is left to this ticket.

## Answer

Decided with the user in a grilling session (5 rounds plus a baseline-reach discussion). Vocabulary is in GLOSSARY.md (Rendering section); the core call is recorded in docs/adr/0008-rhi-shaped-like-webgpu-over-our-own-backends.md.

**Boundary:** this ticket owns the RHI only (device, resources, pipelines, command recording, presentation, lifetime, synchronisation, where a Backend plugs in). Shader authoring, render graph/batching/materials, the 2D/3D scene model and GUI drawing belong to their own tickets.

1. **Own RHI, WebGPU-shaped.** Device, Queue, Buffer, Texture, Sampler, bind groups, render and compute pipelines, Command Encoders and passes with explicit load/store ops and an optional transient-attachment hint. No author-visible barriers, memory heaps or descriptor heaps.
2. **Backends in V1:** Vulkan (reference; Windows and Linux), D3D12 (Windows default, Vulkan selectable), WebGPU (browser), and a first-class null Backend for headless and tests (no software rasteriser in V1). No Dawn or wgpu-native on desktop.
3. **Browser Backend:** `[JSImport]` to `navigator.gpu` with a packed per-Frame command stream replayed by a small JS executor in the worker; not emdawnwebgpu. The Mono AOT/WebGPU worker spike can overturn this.
4. **Lifetime:** 64-bit generational handles, explicit destroy, deferred real destruction until no in-flight frame uses the resource, no finalisers.
5. **Synchronisation:** automatic barriers inside each Backend; 2 frames in flight by default; one author-visible Queue (no async compute/transfer in V1).
6. **Recording:** Command Encoders are per-System and single-use; parallel recording on desktop, submitted in serial System order at a scheduler-inserted point at the end of Render.
7. **Graphics Service:** one Service, one Device, one Surface per Game in V1, swapchain recreated internally on Surface change.
8. **Device loss:** fatal in V1 (Game error handler); recovery deferred and not precluded.
9. **Backend selection:** chosen by launcher packages; non-generic API over an internal non-generic Backend interface with virtual dispatch; unreferenced Backends trimmed.
10. **Uploads/readback:** copy-based Queue writes staged by each Backend; mapped staging is an optional native Feature; readback async-only.
11. **Shaders at the RHI:** precompiled, format-tagged blobs (SPIR-V, DXIL, WGSL, later MSL) with explicit bind layouts; no runtime compilation.
12. **Baseline:** WebGPU default limits and required formats guaranteed by every Backend; anything above is a queried Feature; hardware below is unsupported, not emulated. A Backend may advertise a smaller profile and engine features declare required Features.
13. **Validation:** managed validation layer in dev builds only, debug names forwarded to every Backend, native debug layers behind a dev setting.
14. **No GL/WebGL in V1.** WebGL2 deferred, not precluded. Browser Backend asks for WebGPU compatibility mode when full WebGPU is unavailable, pending a research check. Browsers without WebGPU get an unsupported-browser message.
15. **Design-for check:** Metal is a later native Backend (no RHI change; MSL shader format; binding approach left to the macOS ticket; not via MoltenVK/KosmicKrisp). Mobile is covered by load/store ops plus the transient hint. Consoles and community Backends use a documented but explicitly unstable Backend SPI.

**New tickets / fog surfaced:** research on WebGPU compatibility mode restrictions (new ticket); see the map's Not yet specified for the rest.
