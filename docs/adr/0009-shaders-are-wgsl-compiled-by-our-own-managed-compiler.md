# Shaders are written in WGSL and compiled by our own managed compiler to every Backend's format

Authors write Shaders in standard WGSL, with a thin preprocessing layer for `#import` and variant `#if`; nothing changes the language itself, so a Shader is valid input to any WGSL tool. The engine's own managed Shader Compiler, written in C# with no native dependency, reads a Shader into one typed IR and has one backend per format: SPIR-V (Vulkan), DXIL (D3D12), WGSL (browser WebGPU, re-emitted from the IR rather than passed through) and later MSL (Metal). It runs at build time and in the dev launcher, and is never linked into a shipped Game, so the RHI keeps its rule that it never compiles shaders (ADR 0008). We chose WGSL because it is the intersection of what every target can express, so "a Shader that compiles works on every target" holds by construction, and because its grammar is specified and Tint, naga and the WebGPU CTS give an agent-built compiler large automated oracles. We chose our own compiler over Slang or DXC because those are native tools, Slang's WGSL backend is still experimental and cannot lower mesh, ray-tracing and wave features, and DXC's licence text is unresolved. Authors cannot write HLSL, GLSL or a richer shading language, and cannot use a language feature that WGSL lacks.

The guarantee: a Shader that compiles is valid on every V1 target and behaves the same within WGSL's floating-point accuracy. Anything beyond the Baseline (such as `f16`, subgroups or immediates) must be declared in the Shader and is a build error unless every Backend the launcher links advertises that Feature (ADR 0008). Failures happen at build time, never at runtime, except for what depends on the player's hardware: a Feature a Shader declares as optional is used through an explicit Variant toggle that the Renderer selects at start-up from what the Device reports, and a Feature declared required fails start-up with a named reason when the adapter lacks it (ADR 0008). The build check runs against what each linked Backend can ever advertise.

## How it fits the build

- A managed MSBuild task runs the compiler before C# compile, incrementally, and writes per-Backend Shader Modules (only the formats the launcher's Backends need) and each Shader's reflection data. A source generator reads the reflection only and emits typed C# for bind-group layouts, uniform structs and vertex formats; the Shader owns the layout and no author declares a layout in C# by hand. Packaging and loading of the Shader Modules belongs to the asset pipeline.
- Engine Shaders ship precompiled in all formats in the engine packages, so a game that writes no Shaders never needs the compiler. Authors' Shaders use the same pipeline.
- Variants are an explicit list per Shader, compiled ahead of time. The RHI has no override or specialisation constants in V1, because D3D12 has no direct equivalent; they may return later as a queried Feature.
- In the dev launcher a changed Shader is recompiled in-process and its pipelines are recreated behind stable handles (ADR 0004). A compile error keeps the old pipeline and reports structured diagnostics. A change that alters reflected layout changes generated C# types and so triggers a Game Module Reload instead.
- Compiler diagnostics are structured (code, location, message, fix hint) and readable by people and agents alike.

## DXIL

The DXIL backend is the riskiest part: it needs an LLVM 3.7 bitcode writer, a DXBC-style container and `PSV0` runtime info, none of which is fully specified, and a Shader the validator would reject can still load and then misbehave on a player's machine. It signs with the real validator hash, computed in managed code from Microsoft's open algorithm, and does not use the hash-bypass digest, which would need a redistributed Agility SDK DLL and would hide validator mismatches. D3D12 is the Windows default only once the full managed DXIL backend passes the DXC validator on Windows and Linux CI, matches dxc byte for byte on its derived parts (signatures, PSV0, view-ID state), and runs identically on real hardware and WARP; a throwaway spike showed this for the container, signatures and analysis but did not cover lowering to `dx.op`, so until the full backend exists Vulkan is the Windows default and D3D12 is opt-in. The DXIL backend sits behind the compiler's backend interface so a SPIR-V path can replace it if D3D12 adopts SPIR-V (Shader Model 7, announced September 2024, not seen shipped).

## Considered Options

- **Slang compiled by `slangc`**: one source to SPIR-V, DXIL, WGSL and MSL and ships JSON reflection, but it is a native build tool, its WGSL and Metal backends are still marked experimental, it cannot lower mesh, ray-tracing and wave features, and DXIL goes through DXC.
- **HLSL compiled by DXC, with a second tool for WGSL**: mature DXIL and SPIR-V, but native, no first-party WGSL, and DXC's licence text conflicts between its repo and its NuGet page.
- **WGSL compiled by naga or Tint**: right source language, but both are native, and neither emits DXIL (naga goes through HLSL and then DXC).
- **C#-to-shader (ShaderGen, ComputeSharp)**: familiar to C# authors, but ShaderGen is unmaintained and ComputeSharp is Windows-only.
- **Our own shading language**: could be more ergonomic, but loses the specified grammar, the public test corpora and the by-construction guarantee.
- **Hash-bypass digest for DXIL**: skips computing the hash, but needs an Agility SDK DLL of 1.615 or newer shipped with the game and lets invalid DXIL reach drivers.
- **Runtime shader compilation**: lets authors ship source, but breaks the build-time rule and puts the compiler inside the game.

## Consequences

- Native tools are allowed as test oracles only, in CI and dev and never shipped: `spirv-val`, the DXC validator (`dxv`, or `dxil.dll` on Windows), Tint and naga for differential testing, and the WebGPU CTS. The testing and CI strategy must plan this, and the compiler's conformance corpus.
- The compiler is a maintained, agent-built part of the repo, with a shared IR and one backend per format; writing the DXIL backend is the largest single piece.
- ADR 0008's statement that D3D12 is the Windows default is amended by this ADR: it is gated on the full DXIL backend (the spike passed; lowering to `dx.op` is the remaining risk).
- WGSL's feature set caps what authors can write until the language grows; features that need a Feature (extensions) are the route for anything above the Baseline.
- MSL blobs are text or `.metallib`, decided with the macOS work.
