---
kind: fix
packages: DotNetGE.Text
---
The nightly wall-clock benchmarks now time text layout: `text-layout-short` (20 characters at 24 px), `text-layout-paragraph` (604 characters at 16 px in 480 px) and `text-layout-long` (about 14,000 characters in 40 paragraphs at 14 px in 640 px), each reporting time and allocated bytes for one layout, with a 10 percent allocation alert beside the 25 percent time alert in `eng/benchmarks.json`. The benchmark reaches the internal `TextLayoutBuilder` through `InternalsVisibleTo` for `DotNetGE.Benchmarks` (recorded in ADR 0027); the Text package's public API does not change. Layout is left-to-right only, and the benchmark says so.
