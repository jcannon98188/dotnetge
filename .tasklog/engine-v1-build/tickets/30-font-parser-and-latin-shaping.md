---
kind: ticket
title: Font parser and Latin shaping
status: open
blocked_by: [3]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0018, 0020, 0026).

**What to build:** The managed font parser and the Latin-script shaping engine (GSUB and GPOS).

**Acceptance criteria**
- [ ] Zero diffs against HarfBuzz over OFL-licensed fonts fetched by hash, using recorded outputs, apart from a committed justified allowlist.
- [ ] Suite runs on CoreCLR, NativeAOT and Mono WASM using recorded outputs.
