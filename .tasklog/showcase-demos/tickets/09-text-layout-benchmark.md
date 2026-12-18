---
kind: ticket
title: Text layout benchmark
status: claimed
claimed_by: implementer-09
tags: [ready-for-agent, perf]
created: 2026-12-16
updated: 2026-12-18T00:38:32Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` ticket 54 and ADR 0027.

**What to build:** Ticket 54 did not build the text-layout benchmark because there was no public layout API: `TextLayoutBuilder` is `internal` (src/Text/Layout) and the benchmark project cannot reach it. Decide the narrowest honest way to measure it (a public layout entry point, or `InternalsVisibleTo` for the benchmark project only, recording the decision) and add the benchmark to `tests/DotNetGE.Benchmarks` and the nightly comparison. Layout is currently left-to-right only, so state that in the benchmark's description; do not claim shaping coverage the engine lacks.

**Acceptance criteria**
- [ ] A benchmark lays out short, paragraph-length and long text at fixed font sizes and reports time and allocations per layout.
- [ ] It runs in the nightly comparison with a recorded threshold and reason.
- [ ] The access decision (public API or InternalsVisibleTo) is recorded as an ADR amendment or a note in the ticket answer.
