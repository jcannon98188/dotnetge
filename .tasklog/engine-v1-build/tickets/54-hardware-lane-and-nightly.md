---
kind: ticket
title: Hardware Lane and nightly
status: resolved
blocked_by: [3, 20]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T08:54:21Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0020, 0027).

**What to build:** The self-hosted GPU Hardware Lane, the nightly run (fresh random seeds, Oracle drift checks, benchmarks) and the release gate on the exact commit.

**Acceptance criteria**
- [ ] The Hardware Lane runs the Backend result tests and image tests on a real GPU.
- [ ] The nightly run uses fresh seeds and fails on recorded-output drift.
- [ ] A release cannot proceed unless the Hardware Lane passed on the exact commit.

## Answer

Merged to integration/engine-v1-build as 6b7c6b1; `.\build.cmd ci` exit 0 on rerun (first run failed only on a merge-made `eng/case-counts.json` Core count, 128 vs 131 registered, because tickets 21 and 54 both added Core Cases; fixed to 131 in the merge). Hardware Lane: `build.cmd hardware` runs Rhi.Vulkan (72 Cases), Images.Vulkan and ShadersCompiler (221 Cases, differential D3D12) on a real adapter and fails with DNGE0420 on a software adapter or none. Nightly: `build.cmd nightly` adds seeds from a printed `DOTNETGE_SEED_SALT`, runs the Oracle drift check, refuses a forced seed (DNGE0421); the Merge Gate stays deterministic; `nightly.yml` replaces `oracle-drift.yml`; benchmarks compare against a stored median with a 25% threshold in `eng/benchmarks.json` (reason recorded). Release gate: `hardware-lane.yml` checks out `github.sha` with no inputs; `ReleaseGates` requires the Hardware Lane green on the exact release commit. Finding: nightly fresh seeds failed 2 of 41 Net `PredictionCases` (seed `1147834846546284681`: the Server holds 7401, the oracle says 8); a separate fix implementer was launched. Unverified: the workflows have not run (self-hosted `[self-hosted, windows, gpu]` runner, issue creation on failure, the orphan `benchmarks` branch push); the Hardware Lane has only been seen on NVIDIA/Vulkan (D3D12 hardware selection lives in the Shader Compiler's `Warp.cs` harness, pending ticket 26); benchmark numbers are noisy on a shared desktop. Not implemented: a WGSL grammar-based generator, a text-layout benchmark (no public layout API), a "last nightly green" release gate, and the non-blocking CoreCLR-WASM smoke lane.
