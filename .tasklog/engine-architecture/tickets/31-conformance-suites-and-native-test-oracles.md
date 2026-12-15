---
kind: ticket
title: Conformance suites and native test oracles
status: resolved
type: grilling
created: 2026-12-11
updated: 2026-12-13T15:35:20Z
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

## Comments

From the physics decision (ADR 0019): native Box2D v3 and Jolt are oracles in CI and dev only. Exact functions (narrowphase manifolds, Physics Queries, mass properties, broadphase results) are diffed against them within tolerance; solver behaviour is tested by invariants and scenarios; every scene also runs serially and in parallel and on the scalar and SIMD paths, comparing bytes.

## Answer

Testing is oracle-first (ADR 0020). Every subsystem gets an automated Oracle: a native tool, a specification corpus, a naive test-only reference model or an equivalence check between configurations of our own code. Native Oracles run in CI and dev only.

- **Obtaining and pinning:** a repo manifest (tool, version, source, SHA-256) fetched by one managed script into a git-ignored cache; nothing vendored, nothing built from source; Tint comes via the pinned Chromium for Testing. A missing Oracle skips the test locally and fails CI. Cheap pure Oracles (shaping, physics manifolds, compiler verdicts) also have committed Recorded Oracle Outputs with a scheduled live drift check; validators, GPU and browser runs stay live-only.
- **Policies:** every approximate comparison has an explicit named tolerance (tighten freely, loosen only with a recorded reason); random inputs log seeds, failing seeds are shrunk and committed as regression cases, CI uses fixed seeds per commit and fresh seeds nightly.
- **Suites:** the Backend, Platform Layer and Transport Conformance Suites ship as a package for out-of-tree implementers. The RHI suite is capability-tagged (null Backend: API-semantics subset; real Backends: result tests; fake Backends test Requirement checks). Shader Compiler has five gates (Tint and naga verdict agreement over the CTS and our corpus, spirv-val, the DXIL gate, execution differentials, a random WGSL program generator). Particles use a test-only readback hook against the reference simulator. Text is exact on the Unicode files, zero-diff plus a justified allowlist against HarfBuzz, ratcheting tolerances against FreeType, OFL fonts fetched by hash. GUI layout is defined as CSS-flexbox-identical with Chromium as oracle. Physics per ADR 0019.
- **Images:** no engine-owned software rasteriser; image tests render on real Backends over software adapters and compare with Vulkan-generated goldens within per-test tolerances; the null Backend records command streams for structural assertions.
- **Whole-Game:** the dev launcher records Recordings (start state, Frame Requests, Input Batches, hash checkpoints) that replay on the headless layer as committed regression tests; the Equivalence Harness runs scenarios under serial/parallel, scalar/SIMD and Snapshot restore or Reload at Frame N, comparing World bytes per Frame on one platform and only tolerances and invariants across runtimes.
- **Other oracles:** reference models plus random operation sequences for the ECS, Text Store and Asset Sets; a replication convergence property over a lossy loopback Transport; golden generator-output tests; byte-identical re-bakes and bake-then-load round trips.
- **Runtimes and framework:** headless engine suites run on CoreCLR JIT, NativeAOT and Mono WASM (using recorded outputs); compiler, live-oracle and bake suites are CoreCLR-only; Browser Backend, browser layer and worker protocol suites run in headless Chromium. The engine owns a small reflection-free Case model, runner and NDJSON reporting for SPI suites and every AOT or WASM suite, with a CI case-count check; CoreCLR-only suites use MSTest 4.4 on Microsoft.Testing.Platform.
- **Not decided here:** CI lanes and gates (ticket 38), audio oracles (audio ticket), parser fuzzing (message protocol ticket).
