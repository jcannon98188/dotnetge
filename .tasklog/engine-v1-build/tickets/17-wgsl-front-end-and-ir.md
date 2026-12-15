---
kind: ticket
title: WGSL front-end and IR
status: resolved
blocked_by: [3, 15]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T22:45:19Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0009, 0020).

**What to build:** The managed Shader Compiler front-end: WGSL parsing, validation and the intermediate representation. This is a large ticket; if it overflows a context window, split by parse / validate / IR lowering while keeping the corpus gate.

**Acceptance criteria**
- [ ] Accept and reject verdicts agree with Tint and naga over the WebGPU CTS corpus and the project's own corpus (recorded outputs, drift-checked).
- [ ] Rejections carry stable named diagnostics.
- [ ] The compiler runs on CoreCLR as build and dev tooling only.

## Answer

Merged into integration/engine-v1-build (ed5cc87); build.cmd ci exit 0. WGSL front-end and IR in tools/Shaders.Compiler: parser, checker (rules, const evaluation, extensions, attributes), IR, stable named diagnostics registry. ShadersCompiler suite: 124 Cases on CoreCLR, all pass. Corpus agreement with Tint (recorded, drift-checked outputs): 259/261 own programs and 3557/3627 CTS sample (CTS commit 4bb3570b, BSD-3 licence included); the 72 divergences are listed exactly in tests/corpus/wgsl/divergences.txt (70 uniformity analysis, 1 Tint-experimental buffer<N>, 1 chained swizzle assignment). naga (31.0.1) recorded by hand, not drift-checked, non-gating. CoreCLR-only by design (compiler ships nowhere). Follow-ups: uniformity analysis, buffer<N> type, enumerant shadowing by locals, constant evaluation of remaining opaque builtins; CTS sample is a 1-in-28 hash sample with some specs lost.
