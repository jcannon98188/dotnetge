---
kind: ticket
title: Repo skeleton, build script and Merge Gate
status: claimed
claimed_by: implement-spec-orchestrator
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T17:08:34Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0006, 0027, 0029, 0033).

**What to build:** The repository skeleton and the first Merge Gate, end to end: one solution with one assembly per package in the layout of ADR 0029, a stub `DotNetGE.Sdk`, the dependency allow-list check, analyzers and the banned-API list of ADR 0027 (including the ADR 0033 additions), and a GitHub Actions Merge Gate running on hosted x64 Windows, x64 Linux and arm64 Linux.

**Acceptance criteria**
- [ ] A fresh clone builds with one documented command on Windows and Linux.
- [ ] A change that adds a banned API or a dependency outside the allow-list fails the build with a named diagnostic.
- [ ] A trivial test passes on all three Merge Gate runners.
- [ ] No iOS or Android runtime identifiers or native packs are declared.
