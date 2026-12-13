---
kind: ticket
title: "WebGPU compatibility mode: restrictions and fitness as a browser fallback"
status: resolved
type: research
created: 2026-12-11
updated: 2026-12-11T06:16:13Z
---

## Question

What does WebGPU compatibility mode (Chrome 146+, `requestAdapter({featureLevel: "compatibility"})`) remove or restrict relative to core WebGPU, and which browsers, OSes and GPUs does it reach beyond core WebGPU (Android GLES 3.1, ChromeOS, Windows over D3D11)? Establish from primary sources (the WebGPU spec and compatibility-mode proposal, Chrome status and release notes, other browsers' positions): the exact restriction list (compute, storage buffers, texture view formats, cube arrays, and so on), current shipping status per browser and platform, and whether the RHI Baseline (WebGPU default limits and required formats, ADR 0008) can run in it unchanged. Facts only; the decision on whether the browser Backend falls back to it belongs to a later ticket.

## Answer

Research as of 2026-12-11. Detail, sources and an unverified list: branch `research/webgpu-compatibility-mode`, file `docs/research/20-webgpu-compatibility-mode.md`.

What compat mode removes or restricts (spec: W3C CRD 2026-11-16 and ED 2026-12-08, plus the compat proposal)
- Compat mode is now in the WebGPU spec; the proposal doc's "not standardized" banner is stale. There are no intermediate feature tiers.
- `featureLevel: "compatibility"` gives compat-default limits and no `"core-features-and-limits"` feature. If the browser can't enforce it, it returns a core adapter.
- A device created with `"core-features-and-limits"` lifts every restriction below and returns limits to core defaults.
- Limits (core to compat):
  - `maxTextureDimension1D` and `maxTextureDimension2D`: 8192 to 4096.
  - `maxColorAttachments`: 8 to 4.
  - `maxComputeInvocationsPerWorkgroup`, `maxComputeWorkgroupSizeX` and `maxComputeWorkgroupSizeY`: 256 to 128.
  - `maxUniformBufferBindingSize`: 64 KiB to 16 KiB.
  - `maxInterStageShaderVariables`: 16 to 15.
  - New per-stage limits: storage buffers and storage textures in the vertex stage are 0 (core 8 and 4); storage buffers in the fragment stage are 4 (core 8); storage textures in the fragment stage stay at 4.
  - `vertex_index` and `instance_index` each count toward `maxVertexAttributes`.
  - The other limits are unchanged.
- Textures and views:
  - A texture must declare `textureBindingViewDimension` at creation.
  - No cube-array views; bind-group array views must cover the whole array.
  - One aspect, mip range and swizzle per texture per draw.
  - `viewFormats` must equal the texture format, so there is no sRGB reinterpretation; no `bgra8unorm-srgb`.
  - No `rg32uint`, `rg32sint` or `rg32float` storage binding.
  - No multisampled `rgba16float`, `r32float` or integer formats.
  - No `copyTextureToBuffer` or `copyTextureToTexture` for compressed formats; `copyTextureToTexture` needs `sampleCount` 1.
- Pipeline state: `blend.color`, `blend.alpha` and `writeMask` must be uniform across color targets; `depthBiasClamp` must be 0; texture+sampler pairs are counted per stage.
- WGSL: no `sample_mask` or `sample_index`; only `@interpolate(flat, either)` (no linear or sample interpolation); no `textureLoad` on depth textures; no depth texture with a non-comparison sampler; no `dpdxFine`, `dpdyFine` or `fwidthFine`.
- Not removed: compute, storage buffers and textures (capped as above), indirect draws, 3D textures and bind group counts.

Shipping status
- Chrome: shipped in Chrome 146 (blog 2026-02-25, stable 2026-03-10) on desktop, Android and WebView. Origin trial ran in Chrome 139 to 145; Edge ran its own trial (expired 2026-04-21). Chrome Platform Status still shows "Proposed", which looks like stale metadata.
- Android: the shipping reach is OpenGL ES 3.1 via ANGLE on Android 10+ (MDN says Android only). The Chromium blocklist allows ARM, Qualcomm and Intel with no extra check, and Imagination PowerVR on Android 13+; Samsung Xclipse, Huawei and other vendors are blocked.
- Windows over D3D11: not shipped. In Chromium `main` (commit `4e35dd0d`, read 2026-12-11) Windows defaults to D3D12 only and every D3D11 adapter is blocklisted ("D3D11 backend not fully implemented") unless unsafe flags are set. The Chrome 146 post says Windows with D3D11 is being "explored".
- ChromeOS with GLES 3.1: unclear. The Chrome 146 post says "exploring"; Chrome Platform Status says available where hardware supports it; MDN lists Android only. The generic Android/other-platforms code path would cover ChromeOS, but no confirmation was found.
- Linux: compat is deliberately disabled in Chromium source. macOS: Metal only.
- Firefox: not implemented (Bugzilla 1905951 is NEW, P4, no progress); a compat request logs a console warning and returns a core adapter. Mozilla's position is "approved the spec changes, not committed to implementing".
- Safari: WebKit accepts the string with no compat-specific code seen; Apple's recorded position is that it is not anticipated to ship, because all Apple devices support core WebGPU.

RHI Baseline fit (ADR 0008: WebGPU default limits and required formats)
- A compat device without `"core-features-and-limits"` cannot run the Baseline unchanged. It differs on the limits above, sRGB views and `bgra8unorm-srgb`, rg32 storage and multisampled formats, and the view, copy and WGSL restrictions.
- Dawn's GL backend supports only the compat feature level, so an OpenGL ES 3.1 adapter cannot offer `"core-features-and-limits"`. Not read to the end for all backends.
- A device that has and requests `"core-features-and-limits"` runs the Baseline unchanged. That includes Windows or macOS compat requests, which per the source resolve to D3D12 or Metal core-capable adapters. The adapter features actually returned on Windows and macOS were not tested in a browser.

Unverified (full list in the file)
- ChromeOS status.
- What the released Chrome 146 binary returns, as opposed to Chromium `main` read 2026-12-11.
- Intent to Ship LGTMs (thread read through a summary only).
- What makes Dawn's Vulkan core check fail.
- WebKit's real behaviour behind the string check.
- The Windows 31% and Android 23%/15% motivation figures (Chrome telemetry and the Android dashboard, not independently checked).
- Edge shipping specifics and the current stable Chrome version.
