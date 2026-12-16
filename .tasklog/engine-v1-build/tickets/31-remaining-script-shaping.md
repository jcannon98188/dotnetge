---
kind: ticket
title: Remaining script shaping
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [30]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T15:42:41Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0018, 0020).

**What to build:** Shaping engines for every HarfBuzz-dedicated script beyond Latin, each gated by the committed allowlist of justified divergences.

**Acceptance criteria**
- [ ] Each script engine has zero unlisted diffs against HarfBuzz over OFL fonts fetched by hash.
- [ ] A script engine cannot ship until its gate passes.
