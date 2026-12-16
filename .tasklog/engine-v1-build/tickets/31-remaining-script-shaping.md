---
kind: ticket
title: Remaining script shaping
status: resolved
blocked_by: [30]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T17:25:33Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0018, 0020).

**What to build:** Shaping engines for every HarfBuzz-dedicated script beyond Latin, each gated by the committed allowlist of justified divergences.

**Acceptance criteria**
- [ ] Each script engine has zero unlisted diffs against HarfBuzz over OFL fonts fetched by hash.
- [ ] A script engine cannot ship until its gate passes.

## Answer

Shaping engines for Hebrew, Arabic/Syriac and Thai/Lao are in, each gated against HarfBuzz 15.2.0 over hash-pinned OFL fonts with an empty allowlist (zero unlisted diffs); default-engine gates cover Cyrillic, Greek, CJK, Armenian and Georgian. Unregistered scripts throw NotSupportedException, so an engine cannot ship until its gate passes. build.cmd ci exit 0. NOT built (carry-over): Indic, Khmer, Myanmar, USE and Hangul engines; Arabic fallback shaping, Syriac stch, Thai private-use fallback.
