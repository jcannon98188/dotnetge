---
kind: ticket
title: Text assets and localisation
status: open
blocked_by: [11, 33]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0018, 0026).

**What to build:** Font families and stacks, coverage-based font subsetting at bake, String Tables with a typed key catalogue, CLDR data, run-time locale change, text spans and message markup.

**Acceptance criteria**
- [ ] A missing String Table key is a compile error through the typed catalogue.
- [ ] Locale changes at run time re-resolve text without restart.
- [ ] Plural and format results match CLDR test data.
