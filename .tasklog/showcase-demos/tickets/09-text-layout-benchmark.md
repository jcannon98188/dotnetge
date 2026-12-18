---
kind: ticket
title: Text layout benchmark
status: resolved
tags: [ready-for-agent, perf]
created: 2026-12-16
updated: 2026-12-18T01:20:50Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` ticket 54 and ADR 0027.

**What to build:** Ticket 54 did not build the text-layout benchmark because there was no public layout API: `TextLayoutBuilder` is `internal` (src/Text/Layout) and the benchmark project cannot reach it. Decide the narrowest honest way to measure it (a public layout entry point, or `InternalsVisibleTo` for the benchmark project only, recording the decision) and add the benchmark to `tests/DotNetGE.Benchmarks` and the nightly comparison. Layout is currently left-to-right only, so state that in the benchmark's description; do not claim shaping coverage the engine lacks.

**Acceptance criteria**
- [ ] A benchmark lays out short, paragraph-length and long text at fixed font sizes and reports time and allocations per layout.
- [ ] It runs in the nightly comparison with a recorded threshold and reason.
- [ ] The access decision (public API or InternalsVisibleTo) is recorded as an ADR amendment or a note in the ticket answer.

## Answer

Merged to integration/showcase-demos by fast-forward as c21034c; `build.cmd ci` with DOTNETGE_REQUIRE_D3D12=1 exit 0 on that exact commit. Three scenes in `tests/DotNetGE.Benchmarks/TextScenes.cs` lay out fixed English text in Lato Regular: `text-layout-short` (20 chars, 24 px, 320 px wide), `text-layout-paragraph` (604 chars, 16 px, 480 px), `text-layout-long` (about 14,000 chars in 40 paragraphs, 14 px, 640 px); each reports median time and allocated bytes per layout and checks its own line count. Release run under load (other tickets building on the same machine, indicative only): about 19 us / 20,808 B, about 491 us / 253,872 B, about 11.5 ms / 5,751,014 B per layout; allocation was identical between runs. The scenes are required in the nightly run; `eng/benchmarks.json` keeps the 25 percent time threshold and adds a 10 percent allocation threshold for the text scenes, both with reasons; DNGE0422 is raised for allocation as for time; `nightly.yml` fetches the Lato font first; eight new BenchmarkTests cover config, history format and alerts. The benchmark reaches the internal TextLayoutBuilder through InternalsVisibleTo for DotNetGE.Benchmarks (ADR 0027 Consequences bullet names the rejected public entry point; dependency allow-list and README updated). Layout is left-to-right Latin only and every description says so. FrameBench was not reused (it measures whole GPU frames and says it is not a Benchmarks project); only its allocation-counter method was taken. Not verified: the nightly workflow (self-hosted runner, font fetch step) has not run; allocation alerts have no stored history so they start after the 3-night minimum; without the font the runner skips the scenes (DNGE0423) and the runner test is inconclusive. Follow-up: a 20-character layout allocates about 20 KB and a paragraph about 254 KB, a candidate for a layout optimisation ticket.
