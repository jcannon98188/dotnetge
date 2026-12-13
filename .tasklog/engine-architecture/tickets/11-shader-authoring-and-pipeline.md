---
kind: ticket
title: Shader authoring and pipeline
status: resolved
type: grilling
blocked_by: [10]
created: 2026-12-11
updated: 2026-12-11T04:22:26Z
---

## Question

How are shaders written and delivered across SPIR-V, DXIL and WGSL? Decide the authoring language (HLSL, WGSL, C#-to-shader, other), the compiler/cross-compiler and whether it may be native (a recorded exception to managed-first), build-time vs runtime compilation, how shader changes feed HMR, and reflection-free binding layout generation.

## Evidence

Research reports from this session (not committed to a branch): shader toolchain survey (Slang v2026.23.1, DXC v1.10.2611, naga 31.0.1, Tint, glslang, SPIRV-Cross, managed bindings) and own-compiler feasibility (DXIL container and signing, Mesa nir_to_dxil, gogpu/naga DXIL, WGSL spec and corpora, Shader Model 7 SPIR-V announcement).

## Answer

Decided with the user in a grilling session (4 rounds, after two research reports on shader toolchains and on own-compiler feasibility). Vocabulary is in GLOSSARY.md (Rendering section: Shader, Shader Module, Shader Compiler, Shader Variant); the core call is recorded in docs/adr/0009-shaders-are-wgsl-compiled-by-our-own-managed-compiler.md, and ADR 0008 is amended to gate D3D12 as the Windows default.

**Boundary:** this ticket owns shader authoring, compilation, layout generation, variants and shader hot reload. Shader Module packaging and loading belong to the asset pipeline; the compiler's test corpus and oracle plan belong to testing and CI; the MSL blob form belongs to the macOS work.

1. **Own managed compiler, no native shader tool.** Chosen over Slang (native, experimental WGSL/Metal backends, cannot lower mesh/ray tracing/wave features), HLSL+DXC (native, DXC licence text unresolved) and naga/Tint (native, no DXIL). The user proposed it; agents build it and no humans write the implementation (recorded in the map Notes).
2. **Source language is standard WGSL** plus a thin preprocessor (`#import`, variant `#if`); no change to the language itself, so Tint, naga and the WebGPU CTS stay usable as oracles. No HLSL, GLSL, C#-to-shader or own language.
3. **One typed IR, one backend per format:** SPIR-V, DXIL, WGSL (re-emitted from IR, never passed through) and later MSL. Build time and dev launcher only; never in a shipped Game, so the RHI still never compiles shaders (ADR 0008).
4. **The guarantee:** a Shader that compiles is valid on every V1 target and behaves the same within WGSL's floating-point accuracy. Anything above the Baseline (f16, subgroups, immediates) is declared in the Shader and is a build error unless every linked Backend advertises that Feature. Failures are build-time only.
5. **Delivery:** only the formats a launcher's Backends need are shipped; engine Shaders ship precompiled in all formats so a game that writes no Shaders never needs the compiler; authors' Shaders use the same pipeline.
6. **Build integration:** a managed MSBuild task runs the compiler before C# compile (incremental), writes Shader Modules and reflection; a source generator reads reflection only and emits typed C# bind-group layouts, uniform structs and vertex formats. The Shader owns the layout; no hand-declared C# layouts.
7. **Variants** are an explicit per-Shader list compiled ahead of time; no override or specialisation constants in the RHI in V1.
8. **Hot reload:** recompile in-process in the dev launcher and recreate pipelines behind stable handles (ADR 0004); a compile error keeps the old pipeline; a layout change triggers a Game Module Reload.
9. **DXIL:** signed with the real validator hash computed in managed code (not the hash-bypass digest, which needs a redistributed Agility SDK DLL). D3D12 becomes the Windows default only after a spike proves the DXIL backend; until then Vulkan is the Windows default and D3D12 is opt-in. The DXIL backend sits behind the backend interface so a SPIR-V path can replace it if Shader Model 7 adopts SPIR-V.
10. **Native tools as oracles only, in CI and dev, never shipped:** spirv-val, the DXC validator (dxv / dxil.dll), Tint and naga differential tests, the WebGPU CTS.
11. **Audience:** games on the engine may be written by humans, agents or both; compiler diagnostics are structured (code, location, message, fix hint).

**New tickets / fog surfaced:** a prototype ticket for the managed DXIL emission spike; compiler test corpus and oracle plan (Testing and CI), Shader Module packaging (asset pipeline), MSL blob form (macOS) added to the map's Not yet specified.
