---
kind: ticket
title: Requirements declaration and the start-up path
status: resolved
type: grilling
blocked_by: [27]
created: 2026-12-11
updated: 2026-12-13T16:06:25Z
---

## Question

Detail the Requirement model decided for the browser Backend (ADR 0008 as amended): Renderers, Shaders and Games declare required or optional Features and minimum Limits, checked at build time against what each linked Backend can advertise and at start-up against the actual adapter.

Questions to settle:
- The declaration syntax in the launcher configuration, and how Renderers and engine packages publish their own Requirements.
- The Feature and Limit lists V1 exposes, and what the Baseline-versus-Feature split is for each.
- How a Shader declares optional Features and how the Renderer selects the Shader Variant at start-up (ADR 0009).
- The reason-code set, and how start-up failure surfaces on each Platform Layer: the browser shim's overridable message, and what the desktop layers and the headless layer do.
- How this interacts with device loss, which stays fatal in V1 (ADR 0008).

## Answer

Decided with the user (grilling session). The core call is ADR 0022; ADRs 0008, 0009, 0016 and 0021 are amended; glossary terms Launcher, Start-up Failure, Reason Code, Boot Manifest and Feature Set added, Requirement extended.

1. **Declaration.** Requirements are assembly-level attributes (`RequireFeature` with an `Optional` flag, `RequireLimit`), put by engine packages and Renderers on their own assemblies and by the Game on its Game Module, so they hold for every Launcher. This refines the earlier "in the launcher configuration" call, which would repeat them per Launcher. A Launcher can only add platform-specific Requirements, never remove one. Each Backend assembly publishes the Features it can ever advertise as an attribute; the null Backend publishes all.
2. **Merge and build check.** One source generator in the Launcher project unions the Features (required beats optional, closed over WebGPU's Feature dependencies) and takes the maximum of each Limit. Features are checked against the linked Backends, as a build error naming the declaring assembly; Limits are start-up only. It emits generated C# and, for the browser, the Boot Manifest (required Features, optional Features, minimum Limits, as JSON loaded before the runtime).
3. **Feature list.** One closed, append-only `Feature` enum with WebGPU's names. V1: `depth-clip-control`, `depth32float-stencil8`, `texture-compression-bc`, `timestamp-query`, `indirect-first-instance`, `float32-filterable`, `float32-blendable`, `rg11b10ufloat-renderable`, `clip-distances`, `dual-source-blending`, and the engine-native `persistent-mapped-staging`. The bar: all Backends that can offer it can expose it and, if it changes shader code, all three compiler backends can emit it; the two shader Features are the signature-level-only ones. Deferred: ETC2 and ASTC (D3D12 can never advertise them), sliced-3d and unaligned compression, `shader-f16`, `subgroups`, `subgroup-size-control`, `primitive-index`, `texture-formats-tier1/2`, `bgra8unorm-storage`, `texture-component-swizzle`, `atomic-vec2u-min-max`. `core-features-and-limits` is implicit in the Baseline.
4. **Limits.** WebGPU's list, names and defaults, minus `maxImmediateSize` (35). For the two alignment limits a declaration names the largest tolerated value. `Device.Limits` is what the Device was created with, not the adapter's.
5. **Immediates** are excluded from V1 as a recorded exception to "Baseline = WebGPU defaults" (the spec now gives them a Baseline Limit; ADR 0009 had treated them as a Feature). Per-draw data uses dynamic offsets. **WGSL language extensions** are not Requirements: they are the compiler's language level, and the browser output never relies on a browser's `wgslLanguageFeatures`.
6. **Shaders.** `#require <feature>` joins the Game's required set; `#optional <feature> as <TOGGLE>` adds a toggle for `#if`. The compiler emits `enable` itself, in Variants that use it. A Shader's Variant list is ordered most capable first and must include a Variant needing none of the optional Features. A generated pure selector from the Feature Set picks the first Variant whose Features are present; a Material or Shader Asset resolves it at load.
7. **Start-up path.** The check runs in the Graphics Service during construction, before `Game.Initialize`. Desktop drops adapters that fail a Requirement, ranks discrete, integrated, then software (dev warning), honours a power preference and a dev adapter override, and creates the Device with required plus present optional Features and exactly max(declared, Baseline) Limits. The browser Worker Host does the same comparison itself against `adapter.features` and `adapter.limits` before `requestDevice`, because that call rejects with an unnamed `TypeError` or `OperationError`. `Has` on an undeclared Feature is a dev validation error and false in release.
8. **Reason Codes:** `no-gpu-api`, `no-suitable-adapter`, `feature-missing`, `limit-too-low`, `device-lost`, `version-mismatch`, `boot-failed`, each with structured detail. Browser: the Shim's plain, overridable screen (string or HTML receiving code and detail). Desktop: a native message box through the layer's start-up presenter, stderr, non-zero exit, overridable by a Launcher handler. Headless: a `StartupFailedException`. The null Backend takes a fake adapter profile so every path is testable without a GPU.
9. **Device loss** stays fatal: before the first Frame it is a Start-up Failure; during play it reaches the Game's error handler with the same code, then the per-layer screen if unhandled. Requirements are never renegotiated at runtime, and a Reload that adds a Requirement the Device lacks is rejected as "restart needed".

Design-for check (macOS, mobile, console): a Metal Backend publishes its own capability set, mobile and console layers implement the start-up presenter, nothing assumes a window, JIT or reflection.

Open items surfaced and handed on: how a Target Profile that bakes BC textures contributes `texture-compression-bc` as a Requirement (content formats ticket); the Shader Compiler's accepted language extensions and the exact directive syntax (compiler internals fog).
