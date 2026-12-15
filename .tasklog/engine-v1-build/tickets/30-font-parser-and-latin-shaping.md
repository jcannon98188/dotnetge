---
kind: ticket
title: Font parser and Latin shaping
status: resolved
blocked_by: [3]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T19:14:50Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0018, 0020, 0026).

**What to build:** The managed font parser and the Latin-script shaping engine (GSUB and GPOS).

**Acceptance criteria**
- [ ] Zero diffs against HarfBuzz over OFL-licensed fonts fetched by hash, using recorded outputs, apart from a committed justified allowlist.
- [ ] Suite runs on CoreCLR, NativeAOT and Mono WASM using recorded outputs.

## Answer

Merged into integration/engine-v1-build (d0595e3). Managed OpenType parser (sfnt, cmap, hmtx, GDEF, GSUB, GPOS, TrueType/CFF) and Latin shaper following HarfBuzz 15.2.0; 21 TextShaping Cases (7 hash-pinned OFL fonts x 3 feature sets) with zero diffs vs recorded hb-shape output, on CoreCLR/NativeAOT/WASM. Ad-hoc random runs against live hb-shape were clean (win-x64 only, not committed). Follow-ups: shaper uses its own Unicode 18.0.0 normalisation tables while shared data is 17.0.0; kern table, AAT, fallback mark positioning, RTL/non-Latin unverified.
