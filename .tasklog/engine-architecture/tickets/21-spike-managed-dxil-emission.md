---
kind: ticket
title: "Spike: managed DXIL emission"
status: resolved
type: prototype
created: 2026-12-11
updated: 2026-12-11T18:38:24Z
---

## Question

Can our own managed Shader Compiler emit DXIL that the D3D12 runtime accepts? This gates D3D12 as the Windows default Backend (ADR 0009, amending ADR 0008).

Build a throwaway prototype that emits DXIL (LLVM 3.7 bitcode in a DXBC-style container with DXIL, ISG1/OSG1, PSV0, SFI0 and HASH parts, signed with the real validator hash computed in managed code) for a representative corpus: a sprite vertex/fragment pair, a PBR-style mesh pair, a compute shader with storage buffers, and a post-process fragment. Record: whether every output passes the DXC validator on Windows and Linux, whether each loads and runs in D3D12 on real hardware and on WARP, how large the PSV0/metadata long tail looks, and a rough effort estimate for the full backend. Decide whether D3D12 can be the Windows default, and if not what must change (for example Vulkan stays the Windows default, or D3D12 waits on Shader Model 7 SPIR-V support).

## Evidence

A managed C# backend emitted LLVM 3.7 bitcode and a DXBC container (SFI0, ISG1, OSG1, PSV0, DXIL, signed with the dxc hash computed in managed code) for 8 shaders: sprite VS/PS, PBR VS/PS, post-process VS/PS, two compute shaders with storage buffers.

- DXC validator, Windows (dxc 1.8): 8 of 8 valid.
- DXC validator, Linux (`dxv` + `libdxil.so` from release 1.10.2611, under WSL): 8 of 8 valid; a one-byte corruption is rejected.
- ISG1, OSG1, PSV0, SFI0 byte-identical to dxc's for all 8.
- D3D12 on an RTX 2060 SUPER and on WARP: all 8 load and run. Compute is bit-exact against dxc's DXIL and matches a CPU reference; rendered pixels are identical to dxc's, including mixed-stage pairs (our VS with dxc's PS and the reverse).
- Signature usage masks and the view-ID dependency state (`dx.viewIdState` and the PSV tables) are computed by managed dataflow, not copied, and match dxc exactly on all 8.
- Long tail: PSV0 is 104 to 336 bytes per shader (runtime info, resource binds, signature elements, string and semantic-index tables, view-ID tables); each part has a small deterministic rule. Spike code for container, bitcode, signatures, PSV and analysis is about 780 lines. DXIL part is within about 10% of dxc's size even with an unabbreviated bitcode writer.

## Caveats

- The corpus came from dxc's textual IR via a throwaway frontend: this proves bitcode writer, container, hash, signatures, PSV and derived-data analysis, NOT lowering from our Shader Compiler IR to `dx.op` calls (the bulk of the real work).
- Resource metadata and shader flags were copied from dxc's IR, not computed; root signatures were host-supplied (no RTS0 emitted).
- The Windows validator accepted a deliberately wrong view-ID table; only the byte diff against dxc caught it. The real backend must keep dxc output as a differential oracle for derived data, not rely on the validator alone.
- Control dependence in the view-ID analysis is not handled; no ViewID use, GS/HS/DS/MS or patch constants covered.

## Effort estimate

Wide-error: roughly 6 to 10 kLOC of C# and a few agent-weeks for the full backend. Done in the spike: container, signing, signatures, PSV, derived-data analysis. Remaining: lowering to `dx.op`; the resource model (handles, cbuffer layout, structured and typed buffers, textures); derivatives, wave ops and control flow; shader-flag computation; optional abbreviated bitcode writer; RTS0 emission if wanted; a conformance harness diffing against dxc and the validator. Risk now sits in lowering volume, not feasibility.

## Answer

**Decision (user, HITL): D3D12 is the Windows default Backend, gated.** Managed emission of DXIL that the real DXC validator and D3D12 accept is feasible; the gate is the full backend (including lowering to `dx.op`) passing the validator and byte-for-byte oracle diffs against dxc on the shader corpus. Vulkan stays the fallback and the Linux default. If the gate is not met, Vulkan remains the Windows default (ADR 0009 amendment wording to be adjusted to say the spike passed and the gate is now the full backend, not the spike).

Prototype branch (throwaway, never merged, no PR): `research/spike-managed-dxil`, code in `spikes/managed-dxil/` (commits 0b1c677 and 2d629b0).
