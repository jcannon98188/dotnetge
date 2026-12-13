---
kind: ticket
title: Conformance suites and native test oracles
status: open
type: grilling
created: 2026-12-11
updated: 2026-12-11
---

## Question

Decide what the automated test oracles are, since the engine is built by agents and designs with strong oracles are preferred. Native tools are acceptable as oracles in CI and dev, never shipped.

Questions to settle:
- The shared RHI conformance suite run against every Backend, including the null Backend (ADR 0008).
- The Shader Compiler's conformance corpus and native oracles: spirv-val, the DXC validator, Tint and naga differential tests, the WebGPU CTS, and the DXIL gate (validator on Windows and Linux, byte-for-byte diffs of derived parts against dxc, differential D3D12 execution on hardware and WARP, because the validator alone accepted a wrong view-ID table) (ADR 0009).
- The particle kernel check against a test-only managed CPU reference simulator on every non-null Backend, with test-only asynchronous pool readback (ADR 0014).
- Text: the Unicode conformance files for bidi, line breaking and graphemes, per-script differential shaping tests against HarfBuzz over a font corpus that gates each script engine, rasteriser diffs against FreeType, and the licensing of test fonts (ADR 0015).
- GUI layout conformance tests (ADR 0012).
- Whether image-comparison tests are wanted, and if so against what reference (ADR 0008 left a software rasteriser to this decision).
- How oracles are obtained and pinned in CI.

Out of scope here: CI pipeline structure and lanes (their own ticket).
