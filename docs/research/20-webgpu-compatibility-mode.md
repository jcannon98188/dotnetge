# Research 20: WebGPU compatibility mode

Ticket: `engine-architecture/20`. Research date: 2026-12-11. Facts only; no recommendations or decisions.

Question: what does WebGPU compatibility mode (Chrome 146+, `requestAdapter({featureLevel: "compatibility"})`) remove or restrict relative to core WebGPU, which browsers, OSes and GPUs does it reach beyond core WebGPU, and can the RHI Baseline (WebGPU default limits and required texture formats, ADR 0008) run in it unchanged?

Not repeated here: browser WebGPU support for core, `webgpu.h`, emdawnwebgpu and .NET WASM interop (see `docs/research/02-managed-webgpu.md` on branch `research/managed-webgpu`). ADR 0008 was read from a checkpoint commit (it is not on `main`); the only part used is its Baseline sentence and its Consequences note that the browser Backend "asks for WebGPU's compatibility mode when full WebGPU is unavailable, subject to a research check of what that mode removes".

All sources were fetched on 2026-12-11. "Read" dates matter because the Chromium and Dawn files are moving `main` branches.

## 1. Sources

| Id | Source | Version / date read |
|---|---|---|
| S1 | WebGPU spec, W3C Candidate Recommendation Draft, https://www.w3.org/TR/webgpu/ | CRD dated 16 November 2026, read 2026-12-11 |
| S2 | WebGPU Editor's Draft, https://gpuweb.github.io/gpuweb/ | ED dated 8 December 2026, read 2026-12-11 (compat text matches S1 in the sections checked) |
| S3 | Compatibility mode proposal, https://github.com/gpuweb/gpuweb/blob/main/proposals/compatibility-mode.md (raw: https://raw.githubusercontent.com/gpuweb/gpuweb/main/proposals/compatibility-mode.md) | `main`, status "Merged", created 2023-10-10, read 2026-12-11 |
| S4 | Chrome Platform Status entry "WebGPU Compatibility mode", https://chromestatus.com/feature/6436406437871616 (JSON read from https://chromestatus.com/api/v0/features/6436406437871616) | entry last updated 2026-03-18 by the feature owner, read 2026-12-11 |
| S5 | Intent to Ship thread, https://groups.google.com/a/chromium.org/g/blink-dev/c/N3RlLGCOTJ4/m/loneRTlPBwAJ | posted 2026-01-13, replies 2026-01-14 (read through a fetch-tool summary; see Unverified) |
| S6 | Chrome for Developers, "What's New in WebGPU (Chrome 146)", https://developer.chrome.com/blog/new-in-webgpu-146 (markdown: .../new-in-webgpu-146.md.txt) | published 2026-02-25 |
| S7 | Chrome "What's New in WebGPU" posts for 115, 122, 127, 133, 135, 136, 137, 139 and 147-148 to 155-156 (`https://developer.chrome.com/blog/new-in-webgpu-<n>.md.txt`) | read 2026-12-11 |
| S8 | MDN browser-compat-data `api/GPU.json`, https://github.com/mdn/browser-compat-data/blob/main/api/GPU.json (`requestAdapter` > `options_featureLevel`) | `main`, read 2026-12-11 |
| S9 | Chromium source `gpu/command_buffer/service/webgpu_decoder_impl.cc`, https://chromium.googlesource.com/chromium/src/+/refs/heads/main/gpu/command_buffer/service/webgpu_decoder_impl.cc | `main` at commit `4e35dd0d993ccfcfaa69fb385fd60e6c68c76eb9` (2026-12-11), read 2026-12-11 |
| S10 | Chromium source `gpu/config/webgpu_blocklist_impl.cc`, https://chromium.googlesource.com/chromium/src/+/refs/heads/main/gpu/config/webgpu_blocklist_impl.cc | same commit, read 2026-12-11 |
| S11 | Chromium source `gpu/config/gpu_finch_features.cc`, https://chromium.googlesource.com/chromium/src/+/refs/heads/main/gpu/config/gpu_finch_features.cc | same commit, read 2026-12-11 |
| S12 | Dawn source `src/dawn/native/{Instance.cpp, d3d11/PhysicalDeviceD3D11.cpp, d3d12/PhysicalDeviceD3D12.cpp, vulkan/PhysicalDeviceVk.cpp, opengl/PhysicalDeviceGL.cpp}`, https://dawn.googlesource.com/dawn/+/refs/heads/main/src/dawn/native/ | `main`, read 2026-12-11 |
| S13 | Compat explainer, https://github.com/explainers-by-googlers/webgpu-compatibility-mode/blob/main/README.md | `main`, read 2026-12-11 |
| S14 | WebGPU Fundamentals, "WebGPU Compatibility Mode", https://webgpufundamentals.org/webgpu/lessons/webgpu-compatibility-mode.html | undated page; mentions Chrome 146 as shipping and examples status as of 2026-02-01 (secondary, written by a spec contributor; used only to cross-check S1/S3) |
| S15 | Mozilla `dom/webgpu/Instance.cpp` and `dom/webidl/WebGPU.webidl`, https://hg.mozilla.org/mozilla-central/file/tip/dom/webgpu/Instance.cpp ; Bugzilla 1905951 https://bugzilla.mozilla.org/show_bug.cgi?id=1905951 | `tip` (last change to `Instance.cpp` 2026-11-02, rev `075c69d00f71`); bug last changed 2026-10-20 |
| S16 | WebKit `Source/WebCore/Modules/WebGPU/GPU.cpp`, `GPURequestAdapterOptions.idl`, `GPUFeatureName.idl`, https://github.com/WebKit/WebKit/tree/main/Source/WebCore/Modules/WebGPU | `main`; `GPU.cpp` last changed 2026-11-24 (commit `70a2c249bc`) |
| S17 | Microsoft Edge origin trial page "WebGPU Compatibility Mode", https://developer.microsoft.com/microsoft-edge/origin-trials/trials/0b40bea0-e36c-4be0-8983-254a8004a4e3 | read 2026-12-11 |
| S18 | Chromium release schedule API, https://chromiumdash.appspot.com/fetch_milestone_schedule?mstone=146 | read 2026-12-11 |

## 2. What compatibility mode is, normatively

- Compat mode is in the WebGPU spec now. S1 (CRD 2026-11-16) and S2 (ED 2026-12-08) define `GPURequestAdapterOptions.featureLevel` (`DOMString`, default `"core"`), the adapter's `[[default feature level]]`, a "Compatibility Mode Default" column in the limits table, the `"core-features-and-limits"` feature, and compat validation inline in the algorithms (conditional on the device lacking `"core-features-and-limits"`). Chrome's entry (S4) says the same: "All Compatibility Mode changes have landed in the WebGPU core spec".
- The proposal document S3 still carries a banner saying the proposal "has not been standardized for inclusion in the WebGPU specification" and that implementations "must not expose this functionality". That banner disagrees with S1/S2/S4; S1/S2 are the normative sources and S3 is used here for the numbered restriction list and justifications only.
- `featureLevel` values (S1): `"core"` = default limits plus the `"core-features-and-limits"` feature; `"compatibility"` = Compatibility Mode Default limits and no features (excludes `"core-features-and-limits"`). If the implementation cannot enforce compat validation, `requestAdapter()` treats the request as `"core"`. If the adapter cannot meet the requested level, it returns null.
- `"core-features-and-limits"` (S1 25.1): when enabled on a device, lifts the compat-only validation rules and sets all limits to their default (core) values or better. Always available on adapters from `requestAdapter()` with no arguments. May be unavailable only on compat-defaulting adapters. Core-defaulting adapters enable it automatically; compat-defaulting adapters may support it and it must be requested (S3).
- There are no intermediate "compatibility features" between the two levels (S3).
- Compat apps are valid core apps; a user agent without support ignores the option and returns a core adapter (S3, S13).
- `float32-blendable` is optional at both levels (S3).

## 3. Restriction list (what compat removes or restricts relative to core)

Source: S3 numbering, cross-checked against the validation steps in S1 (every item below has a matching "If device.[[features]] does not contain core-features-and-limits" step or compat-default limit in S1; S14 lists the same set). Everything below is lifted when `"core-features-and-limits"` is enabled. The rationale in S3 for almost all of them is OpenGL ES 3.1 semantics.

What is NOT restricted: compute shaders and compute passes exist (workgroup limits are lowered, not removed); storage buffers and storage textures exist in compute and, with caps, in the fragment stage; indirect draws and dispatches, render bundles, MSAA for non-listed formats, 3D textures, and `maxTextureDimension3D`, `maxStorageBuffersPerShaderStage` (8), `maxBindGroups` (4) and the other limits not listed in section 3.1 keep their core defaults (S3 note under item 10, S1 limits table).

### 3.1 Limits (S1 limits table, S3 item 10, 18, 19)

| Limit | Core default | Compat default |
|---|---|---|
| `maxColorAttachments` | 8 | 4 |
| `maxComputeInvocationsPerWorkgroup` | 256 | 128 |
| `maxComputeWorkgroupSizeX` | 256 | 128 |
| `maxComputeWorkgroupSizeY` | 256 | 128 |
| `maxInterStageShaderVariables` | 16 | 15 |
| `maxTextureDimension1D` | 8192 | 4096 |
| `maxTextureDimension2D` | 8192 | 4096 |
| `maxUniformBufferBindingSize` | 65536 B | 16384 B |
| `maxVertexAttributes` | 16 | 16, but `@builtin(vertex_index)` and `@builtin(instance_index)` each count as one attribute |
| `maxStorageBuffersInVertexStage` (new) | = `maxStorageBuffersPerShaderStage` (8) | 0 |
| `maxStorageTexturesInVertexStage` (new) | = `maxStorageTexturesPerShaderStage` (4) | 0 |
| `maxStorageBuffersInFragmentStage` (new) | = `maxStorageBuffersPerShaderStage` (8) | 4 |
| `maxStorageTexturesInFragmentStage` (new) | = `maxStorageTexturesPerShaderStage` (4) | 4 (same as core's 4 per S1 table) |

The per-stage limits `maxStorageBuffersPerShaderStage` / `maxStorageTexturesPerShaderStage` still apply as well; the effective vertex or fragment limit is the minimum of the two. Per S3 item 18 the vertex-stage zero reflects `MAX_VERTEX_SHADER_STORAGE_BLOCKS`/`MAX_VERTEX_IMAGE_UNIFORMS` being allowed to be zero in GLES 3.1; S14 says about 45% of "these old devices" lack vertex-stage storage buffers and S13 names many Mali devices. Unchanged limits include `maxTextureDimension3D` 2048, `maxTextureArrayLayers` 256, `maxBindGroups` 4, `maxSampledTexturesPerShaderStage` 16, `maxSamplersPerShaderStage` 16, `maxStorageBuffersPerShaderStage` 8, `maxStorageTexturesPerShaderStage` 4, `maxUniformBuffersPerShaderStage` 12, `maxStorageBufferBindingSize` 128 MiB, `maxBufferSize` 256 MiB, `maxVertexBuffers` 8, `maxComputeWorkgroupSizeZ` 64, `maxComputeWorkgroupStorageSize` 16384, `maxComputeWorkgroupsPerDimension` 65535 (S1).

### 3.2 Texture, view and format restrictions

1. A texture declares `textureBindingViewDimension` at creation (new `GPUTextureDescriptor` member, defaulted like `createView()`); binding a view of any other dimension for sampling is a validation error. `"2d"` requires `depthOrArrayLayers` 1; `"cube"` requires exactly 6. (items 1, 14)
2. `cube-array` view dimension is disallowed. (item 4)
3. Array texture views in bind groups must cover the whole array (`baseArrayLayer` 0, `arrayLayerCount` = array size). (item 6)
4. Within one draw, views of the same texture may not differ in `aspect`, `baseMipLevel`, `mipLevelCount` or `swizzle` (one set per texture, validated at draw time). (item 5)
5. No format reinterpretation: `viewFormats`, if given, must equal the texture's format (so `rgba8unorm` cannot be viewed as `rgba8unorm-srgb`). In S1 the rule is that formats differing only in `-srgb` are view-compatible only with `"core-features-and-limits"`. (item 13)
6. `bgra8unorm-srgb` textures are disallowed (S1 format table lists `"core-features-and-limits"` as the required feature for that format). (item 15)
7. `rg32uint`, `rg32sint`, `rg32float` lose write-only and read-only storage binding. (item 8)
8. Multisampling: `rgba16float` and `r32float` cannot be multisampled; all integer formats (`r8uint/sint`, `rg8uint/sint`, `rgba8uint/sint`, `r16uint/sint`, `rg16uint/sint`, `rgba16uint/sint`, `rgb10a2uint`) cannot be multisampled. `r16float`, `rg16float`, `rg32float`, `rgba32float` (and `rg11b10ufloat` with its feature) keep their core multisample behaviour per the S3 comparison tables. (items 22, 23)
9. `copyTextureToBuffer()` and `copyTextureToTexture()` are invalid for compressed formats; `copyTextureToTexture()` requires `sampleCount` 1 on both textures. (items 3, 12)
10. Maximum texture sizes 1D/2D drop to 4096 (see 3.1).

### 3.3 Pipeline and render-state restrictions

11. All `GPUColorTargetState`s in a fragment state must share `blend.color`, `blend.alpha` and `writeMask`. (item 2)
12. `depthBiasClamp` must be 0. (item 9)
13. Texture+sampler combinations used per stage are counted against `maxSampledTexturesPerShaderStage` and `maxSamplersPerShaderStage` (external textures count as 1 + 3 per combination). (item 21)

### 3.4 WGSL restrictions (validated at shader module or pipeline creation)

14. No `sample_mask` or `sample_index` builtins. (item 7)
15. No `@interpolate(linear, ...)` and no `sample` sampling; only `flat` with `either` is allowed (no `flat` or `flat, first`). (items 11, 17)
16. No `textureLoad` on `texture_depth`, `texture_depth_2d_array`, `texture_depth_cube` (depth formats bound as `texture_2d<f32>` are unaffected). (item 16)
17. No depth texture used with a non-comparison sampler. (item 20)
18. `dpdxFine`, `dpdyFine`, `fwidthFine` unreachable from an entry point (coarse variants allowed). (item 24)

## 4. Where compat mode reaches, per primary sources

### 4.1 Design intent (S3, S4, S6)

- Motivation figures (from S3/S4, source `developer.android.com/about/dashboards` for Android; the Windows figure is Chrome telemetry quoted by the Chrome team without a link): 31% of Chrome-on-Windows users lack D3D11.1 or higher; 23% of Android users lack Vulkan 1.1 and 15% lack Vulkan entirely; ChromeOS has low Vulkan penetration and near-universal OpenGL ES 3.1.
- Target APIs named in S3/S4: D3D11 and OpenGL ES (3.1). S13 records a rejected alternative: lowering the bar to OpenGL ES 3.0 "would exclude GPU Compute functionality" and add only about 3.3% reach on Android.
- Kai Ninomiya's reply in the Intent thread (S5, per summary) describes compat as "mostly for old and very-low-spec/below-baseline Android devices".

### 4.2 Chrome / Chromium: milestones (S4, S7, S8, S18)

| Milestone | Date | Fact |
|---|---|---|
| Chrome 115 | (2023) | Experimental WebGPU on D3D11 behind `--enable-unsafe-webgpu --use-webgpu-adapter=d3d11` (S7, 115 post) |
| Chrome 122 | (2024) | "Compatibility mode (feature in development)" announced for D3D11 and OpenGL ES (S7) |
| Chrome 127 | (2024) | Experimental OpenGL ES backend on Android via flags and `--use-webgpu-adapter=opengles` (S7) |
| Chrome 133 | (2025) | `featureLevel: "compatibility"` replaces the experimental `compatibilityMode` option (S7); removed in 137 |
| Chrome 135 | (2025) | `chrome://flags/#enable-unsafe-webgpu` alone enables compat on Android (S7) |
| Chrome 139 | stable 2025-08-05 (S18) | `"core-features-and-limits"` feature added; origin trial for compat starts (desktop, Android, WebView), runs through 145 (S4 stage data, S7) |
| Intent to Ship | 2026-01-13 | Posted to blink-dev (S4, S5); TAG review "Issues addressed" (S4) |
| Chrome 146 | early stable 2026-02-25, stable 2026-03-10 (S18) | Ships on desktop, Android and WebView per S4 (`desktop 146, android 146, webview 146`); S6 blog dated 2026-02-25 titled "Support WebGPU compatibility mode on OpenGL ES 3.1" |
| Chrome 147 to 156 | to 2026-12 | The What's New posts for 147-148 through 155-156 contain no further compat announcement; the only compat-adjacent line is 151-152 "OpenGL now supports transient attachments for texture formats containing depth or stencil" (Dawn updates) |
| Edge | OT expiry 2026-04-21 | Edge ran its own origin trial (S17, start date not stated on the page) |

Chrome's Platform Status page lists status text "Proposed" and `is_released: false` (S4, last updated 2026-03-18) while its own milestone fields say 146; that status field looks stale.

### 4.3 What Chrome 146+ actually does per platform

Two kinds of statement exist and they differ:

- Stated intent / marketing (S6, S4): S6 says "While starting with Android, the team is exploring support for other devices, such as ChromeOS with OpenGL ES 3.1 and Windows with Direct3D 11." S4 says "All platforms will eventually have support. Will immediately be available on Android, Android WebView, ChromeOS, Mac, and Windows, where hardware support is available. Linux is planned to have WebGPU support in the future, so this feature will become available when WebGPU does." MDN-BCD (S8) says: Chrome 146, `partial_implementation`, note "Compatibility mode supported only on Android 10.0 and above (running OpenGL ES 3.1 and above)", mirrored to Chrome Android, Edge, WebView, Opera, Samsung Internet.
- Chromium and Dawn source on `main`, 2026-12-11 (S9, S10, S11, S12). The decoder (S9) builds the compat feature level when `requestAdapter` asks for it and either `kWebGPUCompatibilityMode` is on (`BASE_FEATURE(kWebGPUCompatibilityMode, base::FEATURE_ENABLED_BY_DEFAULT)`, S11) or the safety level is unsafe/experimental. Backend search order when no `--use-webgpu-adapter` override is given:

| Platform | Default backend list (S9) | Notes |
|---|---|---|
| Windows | `D3D12` only | No D3D11 and no OpenGL ES in the default list. D3D11 adapters are always blocklisted: `info.backendType == D3D11` gives reason "crbug.com/41479539: D3D11 backend not fully implemented" (S10); the blocklist is bypassed only with `--enable-unsafe-webgpu` or `--disable-dawn-features=adapter_blocklist` (S9). D3D12 adapters from vendors other than AMD, Intel, NVIDIA, Microsoft are blocklisted ("WindowsLimitedSupport"); Qualcomm is behind `kWebGPUQualcommWindows` (enabled by default) plus a device/driver string list (S10, S11). |
| macOS / iOS | `Metal` only | (S9) |
| Linux | `Vulkan` if Chrome's GL context is Vulkan or the Vulkan-via-GL-interop path is on, else `Null` | Code comment: "Deliberately disable compat on linux." (S9) |
| Android, ChromeOS and the other `#else` platforms | `Vulkan`, then `OpenGLES` | On Android the OpenGLES adapter additionally requires `kWebGPUAndroidOpenGLES` (enabled by default, S11). OpenGLES adapters are only accepted when Chrome's GL implementation is ANGLE-on-EGL (S9). |

Dawn feature-level support (S12):
- OpenGL ES backend: `SupportsFeatureLevel` returns true only for `Compatibility`. Initialisation requires OpenGL ES 3.1 and, below ES 3.2, `GL_EXT_color_buffer_float`, plus a robustness entry point (`glGetGraphicsResetStatus` via ES 3.2, `GL_KHR_robustness` or `GL_EXT_robustness`). A source comment says the GL(ES) backend "is the default WebGPU compat adapter on Android 10/11 Mali devices".
- D3D11 backend: Core needs D3D feature level 11_1; Compatibility needs 11_0 (a TODO in the code notes the mapping is approximate, `dawn:1820`). The backend exists in Dawn but Chrome does not enable it by default (above).
- D3D12 backend: `SupportsFeatureLevel` returns true for any level. Vulkan backend: Compatibility always true; Core true only when the physical device passes Dawn's core checks (`mSupportsCoreFeatureLevel`), so a Vulkan device that fails the core checks can still be offered as compat. What exactly fails the core check was not read.
- `requestAdapter` in Dawn creates one adapter per physical device with the requested feature level (S12 `Instance.cpp`).

Android vendor and OS gates in the blocklist (S10), as of the commit above:
- ARM: Vulkan needs Android 12+ ("S"); OpenGLES "Android 10+ (currently Chrome's minimum, so no version check here)".
- Qualcomm and Intel: Vulkan needs Android 12+; no OpenGLES-specific gate in the code.
- Imagination (PowerVR): Vulkan needs Android 16+ ("BAKLAVA"); OpenGLES needs Android 13+ ("T"); driver string `*:*:PowerVR*25.1*` blocked.
- Samsung Xclipse and Huawei Maleoon: blocked on Android.
- Any other vendor: blocked ("AndroidOtherVendor").
- CPU adapters blocked everywhere.

### 4.4 Summary of reach beyond core, as Chromium source supports it today

- Android GLES 3.1: yes. Chrome on Android 10+ with ARM, Qualcomm, Intel or (Android 13+) Imagination GPUs gets an OpenGL ES (via ANGLE) compat adapter where Vulkan-core is unavailable (S8, S9, S10, S11). Core WebGPU on Android needs Android 12+ on Vulkan (S10; see also research 02 on Android core support).
- ChromeOS GLES 3.1: the code path exists (the `#else` backend list includes OpenGLES; S9) with no ChromeOS-specific compat gate found; S6 calls it "exploring"; S4 lists ChromeOS as immediately available "where hardware support is available"; S8 (MDN-BCD) mentions only Android. No primary source states that ChromeOS GLES compat devices are confirmed working or shipped.
- Windows over D3D11: not shipped in default Chrome. The D3D11 backend is blocklisted as "not fully implemented" and absent from the default backend list (S9, S10). Compat requests on Windows resolve to D3D12 adapters (S9). The Windows motivation figure (31% lacking D3D11.1) therefore is not addressed by a default-enabled D3D11 path in current Chromium `main`.
- Linux: compat deliberately disabled (S9). macOS: Metal only (S9).
- Non-Chromium browsers: see 4.5.

### 4.5 Other browsers (S4, S8, S15, S16)

- Firefox: compat not implemented. `dom/webgpu/Instance.cpp` on `tip` accepts `featureLevel: "compatibility"`, logs a console warning "which is not yet supported; returning a "core"-defaulting adapter for now" and points to Bugzilla 1905951 "Implement WebGPU Compatibility mode" (status NEW, severity S3, priority P4, created 2024-07-02, last changed 2026-10-20, no comments beyond the opening post). Firefox's WebIDL already lists `"core-features-and-limits"`. MDN-BCD: Firefox `featureLevel` support `false`. Position in the Chrome entry (S4): Mozilla "approved all of the spec changes" in the working group "but has not committed to implementing it yet". No entry exists in `mozilla/standards-positions` per S4 text.
- Safari / WebKit: `GPU.cpp` on `main` treats `"core"` and `"compatibility"` as the valid strings (anything else resolves null) and `GPUFeatureName.idl` lists `"core-features-and-limits"`; I found no compat-specific code path in that file (see Unverified). MDN-BCD: Safari `featureLevel` `false`. Position in S4: Apple "approved all of the spec changes, but it is not anticipated that this feature will ship in Safari since all Apple devices on the market can support the full Core WebGPU spec". No entry in `WebKit/standards-positions` per S4 text.
- Edge: Chromium-based; S8 mirrors Chrome 146 with the same Android-only note; S17 shows an Edge origin trial that expired 2026-04-21.
- Web developer signal in S4: Unity says compat "will be an automatic fallback for when Core mode is not available for Unity applications" (field text in the entry).
- W3C: TAG review `w3ctag/design-reviews#1063`, status "Issues addressed" (S4). WebGPU CTS has a `compatibility=1` mode and Dawn CI runs it (S4 `wpt_descr`).

Net: only Chromium implements it. For Firefox and Safari a compat request returns a core adapter (or per S16 something equivalent to core), which is the spec-sanctioned fallback.

## 5. Can the RHI Baseline run in compat mode unchanged?

Baseline per ADR 0008: WebGPU's default limits and required texture formats. Comparison against the data above (facts only):

- Limits: the compat defaults differ from the core defaults on nine limits (section 3.1). A compat-defaulting device that does not have `"core-features-and-limits"` does not offer the Baseline limit values for `maxColorAttachments` (4 vs 8), compute workgroup invocations and sizes X/Y (128 vs 256), `maxInterStageShaderVariables` (15 vs 16), `maxTextureDimension1D/2D` (4096 vs 8192), `maxUniformBufferBindingSize` (16384 vs 65536), nor vertex-stage storage buffers/textures (0) and fragment-stage storage buffers (4 vs 8). `maxVertexAttributes` is nominally 16 but is reduced in effect by vertex_index/instance_index use.
- Required formats and usages that core guarantees but compat removes: `bgra8unorm-srgb`; storage binding of `rg32uint/sint/float`; multisampling of `rgba16float`, `r32float` and all integer formats; sRGB/non-sRGB view reinterpretation; compressed-format texture-to-buffer and texture-to-texture copies; multisampled texture-to-texture copies.
- Binding/view model differences that an RHI modelled on core WebGPU views would hit: sampled textures must declare `textureBindingViewDimension` at creation; no cube-array views; whole-array views only in bind groups; one aspect/mip-range/swizzle per texture per draw.
- Shader constraints: the WGSL items in section 3.4 apply to precompiled WGSL shaders passed to `createShaderModule`/pipelines.
- Not removed: compute, storage buffers and storage textures (with the stage caps above), indirect draws, MSAA on the unrestricted formats, 3D textures, bind group count and per-stage resource counts.
- Escape hatch defined by the spec: if the adapter has `"core-features-and-limits"` and the app requests it on `requestDevice`, all of the restrictions above are lifted and the device has core defaults (S1 25.1). Per S3 core-defaulting adapters always have it; compat-defaulting adapters "may". Which real devices have it is a runtime property: in the Chromium source above, a Windows/macOS compat request is served by a D3D12/Metal adapter (core-capable hardware; S6 says Chrome "will return a Core-capable adapter" in that case), whereas an OpenGL ES backend adapter supports only the Compatibility feature level (S12) and so cannot carry `"core-features-and-limits"`.
- Therefore: on a compat device without `"core-features-and-limits"` (the OpenGL ES 3.1 path, and any Vulkan-below-core device), the Baseline as defined by ADR 0008 (core default limits and required formats) is not met unchanged. On a device that has and requests `"core-features-and-limits"`, the Baseline is met unchanged.
- A Baseline defined as the intersection of core and compat defaults is not what ADR 0008 says; the ADR defines it as WebGPU's default limits and required formats (section above does not evaluate such an alternative).

## 6. Unverified / gaps

- The Intent to Ship thread (S5) and the Chromium Platform Status "Intent" stage text were read through a fetch tool's summary and via S4's JSON; the full thread (including any LGTMs from API owners and the exact text of Kai Ninomiya's 2026-01-14 reply) was not read. The "mostly for old and very-low-spec/below-baseline Android devices" quote is from that summary and was truncated mid-reply.
- Whether ChromeOS GLES compat devices work in shipping Chrome: only the generic `#else` backend list in S9 and the contradictory statements in S4/S6/S8 were found; no ChromeOS-specific blocklist gate, test result or release note was found. Chrome Android's Samsung Internet and WebView platform behaviour is taken from S8 mirrors and S4's WebView milestone, not tested.
- Whether Chrome on Windows over D3D12 actually returns a compat-defaulting adapter that lacks or has `"core-features-and-limits"`: source shows the feature level is passed to Dawn and D3D12 reports support for any level (S12); the exact adapter feature set returned was not tested in a browser.
- What makes `mSupportsCoreFeatureLevel` false in Dawn's Vulkan backend (that is, which Vulkan devices are reached only by compat) was not read.
- The Windows 31% figure has no primary link (Chrome telemetry); the Android 23%/15% figures link to Android dashboards but the numbers were not re-read there.- WebKit: only `GPU.cpp`, the options IDL and the feature-name IDL were read; whether the adapter implementation behind `GPU.cpp` treats `"compatibility"` differently was not checked. No WebKit or Mozilla standards-positions entries exist per S4; I did not independently search those repos.
- Firefox mobile/Android WebGPU is outside this ticket and was not checked.
- Edge: S17 gives only an expiry date; no Edge-specific shipping statement was found. Edge presumably follows Chromium 146 behaviour (S8 mirror).
- Chrome Platform Status "Proposed" status text and `is_released: false` vs milestone 146 inconsistency (4.2): treated as stale metadata, not confirmed with the owners.
- The Chromium and Dawn files are `main`, not the branch that shipped in 146 (`chromium/7632` to `7680` range for the 146 Dawn updates, S6). Behaviour in the released Chrome 146 binary, or in the current stable milestone as of 2026-12-11, could differ from `main` at commit `4e35dd0d`. The current stable Chrome version was not looked up.
- The compat rows for individual texture-format capability tables (which cell of each multi-column row `"core-features-and-limits"` applies to) were taken from S3's prose and tables, not from a rendered S1 table; S1's flattened text agreed on the formats involved but not column positions.
- The proposal banner (S3) vs spec inclusion (S1, S2, S4) discrepancy in section 2 was not resolved with the editors.
- A numeric count of devices or users reachable beyond core was not found in any primary source beyond the motivation figures above.
