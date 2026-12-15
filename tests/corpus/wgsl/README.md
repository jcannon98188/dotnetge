# WGSL corpus

The programs and recorded verdicts that gate the Shader Compiler (ADR 0009, ADR 0020). `tests/DotNetGE.Shaders.Compiler.Cases/CorpusAgreementCases.cs` reads everything here.

## Contents

| Path | What it is |
| --- | --- |
| `own/*.wgsl` | The project's own programs, written for this compiler (261). A name ending `-ok` must be accepted and one ending `-bad` rejected. |
| `cts/*.wgsl` | A deterministic sample (3627 programs) of the WebGPU CTS shader-validation tests. Third-party test data, see below. |
| `own.tint.verdicts.txt`, `cts.tint.verdicts.txt` | Tint's verdict on each program: `name TAB accept` or `name TAB reject`. Recorded from the pinned Tint (`recordings.json` entries `tint-wgsl-own` and `tint-wgsl-cts`) and drift-checked nightly. These gate the compiler. |
| `cts-expectations.txt` | What the CTS test asserts for each `cts/` program (`accept` or `reject`). It comes from the CTS source, not from running an implementation. |
| `own.naga.verdicts.txt`, `cts.naga.verdicts.txt`, `naga.json` | naga's verdict on each program, with the SHA-256 of the program the verdict was recorded for. Recorded by hand with `eng/oracles/wgsl/record-naga.mjs` (naga is published only as a Rust crate, and nothing is built from source), so it is not drift-checked. It is compared and reported by the Cases and does not gate: naga lags Tint on newer WGSL. |
| `divergences.txt` | The programs on which the compiler knowingly disagrees with Tint, one `set/file TAB category` per line. The Cases require the list to be exact, so it only ever shrinks. |

## Where agreement stands

Compiler against Tint: 259 of 261 own programs and 3557 of 3627 CTS programs, every other program is a listed divergence. The 72 divergences are:

- `uniformity-analysis` (70): the compiler has no uniformity analysis (WGSL 14.2), so it accepts programs Tint rejects for non-uniform control flow reaching a barrier or a derivative.
- `buffer-type` (1): Tint accepts its experimental `buffer<N>` type, which the compiler does not know.
- `tint-accepts-chained-swizzle-assignment` (1): Tint accepts `v.xy.x = 1.0`; the CTS expects a rejection and so does the compiler.

Agreement of the other recordings, for context: the CTS expectations agree with Tint on 3593 of 3627 programs, and the compiler agrees with naga on 250 of 261 own and 2945 of 3627 CTS programs.

## The CTS sample

- Source: https://github.com/gpuweb/cts at commit `4bb3570b7ec5a0b76926627fd6ac1a07c437b718`, directory `src/webgpu/shader/validation`. License: BSD 3-Clause, `CTS-LICENSE.txt` beside this file.
- Method (`eng/oracles/wgsl/extract-cts.mjs`, `merge-cts.mjs`, `sample-cts.mjs`, run by hand, not by the build): the CTS test bodies run against a stub GPU object whose `expectCompileResult` records the program and the expectation, with no GPU or WGSL implementation involved. Each test is subsampled to at most 6 parameter sets, programs over 20000 characters are dropped, programs that two tests expect differently are dropped, and the result is sampled by hash: a program is kept when its SHA-256 is divisible by 28, and every test keeps at least its lowest-hash program.
- What is missing: tests whose parameter generators the stub could not run, and the slice that hung during extraction, are absent. The sample is a sample, not the whole CTS.
- Files are named after the spec file, the test name and a hash prefix. They are kept byte for byte (`tests/corpus/** text eol=lf`; a program that carries a byte order mark keeps it).

## Re-recording

- Tint: `dotnet run --project eng/Build -- oracles record tint-wgsl-own tint-wgsl-cts` (see `eng/oracles/README.md`).
- naga: `cargo install naga-cli --version <version in naga.json> --locked`, then `node eng/oracles/wgsl/record-naga.mjs <path to naga>`. Do this when a program changes or the pinned version changes; the Cases fail when a program's hash no longer matches its naga record.
- After changing the compiler, run the Cases: they name each new disagreement, and each divergence that no longer applies.
