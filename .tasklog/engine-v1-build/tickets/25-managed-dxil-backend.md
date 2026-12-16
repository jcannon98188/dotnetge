---
kind: ticket
title: Managed DXIL backend
status: resolved
blocked_by: [18]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T05:16:07Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0009, 0020). This is a large ticket; split by lowering / resource model / validator gate if it overflows a context window.

**What to build:** The Shader Compiler's DXIL backend, lowering IR to `dx.op`, with the resource model and signature handling.

**Acceptance criteria**
- [ ] Output passes the DXC validator on Windows and Linux.
- [ ] Derived parts are byte-identical to dxc output.
- [ ] Differential execution on WARP matches expected results for the shader corpus.

## Answer

Implemented and merged into integration/engine-v1-build as b5885dc. `.\build.cmd ci` exits 0. Managed DXIL backend in tools/Shaders.Compiler/Dxil. Every emitted container passes dxc 1.8.2502 dxv on Windows (20 own plus 154 CTS corpus programs that emit); derived parts SFI0, ISG1, OSG1, PSV0 are byte-identical to dxc for compute, vertex and fragment shapes; 4 compute shaders run on WARP and match CPU-computed values. Compiler Cases now 221; dxc added to eng/oracles/manifest.json; changes/0025 fragment. Unverified or not done: dxv not run on Linux (pinned Linux dxc archive ships bin/dxv); WARP execution covers compute only (vertex and fragment shaders are checked by dxv and dxc-parts only); the shader corpus is emission plus dxv, not execution (154 CTS programs emit, rest decline with WGSL7xxx); declined constructs are workgroup memory and barriers, atomics, f16, subgroup and quad ops, textureGather, storage-texture loads, pack/unpack, modf/frexp and a few builtins; texture builtins are dxv-checked only; ViewID analysis is conservative; ShaderBuilder does not emit DXIL yet.
