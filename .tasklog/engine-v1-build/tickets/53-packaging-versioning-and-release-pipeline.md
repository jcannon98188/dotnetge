---
kind: ticket
title: Packaging, versioning and release pipeline
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [2]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T17:37:32Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0027, 0029, 0030).

**What to build:** The lockstep Engine Version, Stable and Unstable API tiers with the public-API check, Change Fragments gated in the Merge Gate, and the release pipeline with trusted publishing.

**Acceptance criteria**
- [ ] A change to a Stable API without a version-appropriate Change Fragment fails the Merge Gate.
- [ ] A dry-run release packs every package at one lockstep version.
- [ ] Publishing uses trusted publishing with no long-lived secret.
