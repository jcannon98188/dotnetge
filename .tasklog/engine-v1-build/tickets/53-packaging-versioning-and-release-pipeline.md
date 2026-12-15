---
kind: ticket
title: Packaging, versioning and release pipeline
status: resolved
blocked_by: [2]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T17:59:47Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0027, 0029, 0030).

**What to build:** The lockstep Engine Version, Stable and Unstable API tiers with the public-API check, Change Fragments gated in the Merge Gate, and the release pipeline with trusted publishing.

**Acceptance criteria**
- [ ] A change to a Stable API without a version-appropriate Change Fragment fails the Merge Gate.
- [ ] A dry-run release packs every package at one lockstep version.
- [ ] Publishing uses trusted publishing with no long-lived secret.

## Answer

Merged into integration/engine-v1-build (28eac55). Public-API tier analyzer (DNGE0301-0303), Change Fragment gate (`fragments` lane, DNGE0201-0204), lockstep dry-run release (`build release`, 42 packages at 0.1.0 + symbols, local feed), release.yml with NuGet trusted publishing (tag-only, OIDC). Unverified: real nuget.org publish and workflows on real runners. Not done: package diff vs previous release, nightly prerelease feed, promote-unshipped step, tag-on-main check, SDK consumer version checks, license. Note for later tickets: new public API needs PublicAPI.*.txt lines plus a changes/ fragment.
