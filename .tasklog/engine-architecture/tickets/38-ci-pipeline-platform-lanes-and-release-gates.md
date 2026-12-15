---
kind: ticket
title: CI pipeline, platform lanes and release gates
status: resolved
type: grilling
blocked_by: [27, 31]
created: 2026-12-11
updated: 2026-12-13T19:27:46Z
---

## Question

Decide the CI structure that runs the oracles and enforces the standing rules.

Questions to settle:
- The desktop NativeAOT and trim-compatibility publish gate on Windows and Linux (ADR 0006), and the analyzers that enforce the no-reflection rule.
- The browser lane: headless Chromium on software adapters, how Firefox and Safari are covered, and the non-blocking CoreCLR-WASM smoke lane (ADR 0006).
- GPU runners versus WARP and software Vulkan, and which suites run where; hardware-dependent differential D3D12 execution.
- Start-up reason-code tests and the headless lane.
- Gates for merging and for releases, performance regression tracking, and what agent workflows need from CI (fast feedback, structured output).

## Comments

From the conformance suites decision (ADR 0020): this ticket inherits the tolerance policy (named tolerances, loosening needs a reason), the seed policy (fixed seeds per commit, fresh seeds nightly), the runtime split (headless suites on CoreCLR, NativeAOT and Mono WASM; compiler, live-oracle and bake suites CoreCLR-only; browser suites in headless Chromium), the Oracle manifest and its scheduled drift check, and the CI case-count check. It decides lanes, which suites gate a commit versus run nightly, and where hardware runs (the DXIL gate and image tests on hardware).
From the GUI text input decision (ADR 0026): the caret and selection differential Oracle is headless Chromium `contenteditable` over the engine-baked fonts, beside the flexbox one (ADR 0012), so the Chromium lane must run it; `WordBreakTest` and `BidiCharacterTest` are exact Unicode-file gates. IME Recordings replay on the headless layer in the same lane as other Recordings.

## Answer

Decided in ADR 0027. CI is GitHub Actions. The Merge Gate runs only on hosted x64 Windows and Linux runners, deterministic with fixed seeds and no GPU hardware: analyzers (AOT and trim analyzers, a banned-API list with an allowlist limited to HMR and dev-launcher assemblies, and the NativeAOT publish, all warnings as errors), the headless suites on CoreCLR, NativeAOT and Mono WASM (including start-up Reason Code tests and Recording replays), the hardware-free Shader Compiler gates including D3D12 differential execution on WARP, image tests on software adapters, the headless Chromium lane (Linux, SwiftShader, pinned in the Oracle manifest, no Firefox or Safari lane), deterministic performance budgets and the Case-count check. Nightly runs fresh seeds, the WGSL generator, the drift check, the non-blocking CoreCLR-WASM smoke lane and wall-clock benchmarks (alert only) on the one self-hosted Windows GPU runner. That runner is the Hardware Lane (D3D12 DXIL differential on hardware, image tests on real drivers), run nightly and on every release candidate; a release requires the Merge Gate, the last nightly, a clean drift check, the browser budgets and a green Hardware Lane on the exact commit, with no waiver. Every lane wraps one repo build script and emits NDJSON, JUnit and a failure summary with a rerun command. V1 builds win-x64 and linux-x64 only and has no macOS lane. Glossary: Merge Gate, Hardware Lane. ADR 0020 pointer updated.
