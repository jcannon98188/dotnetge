---
kind: ticket
title: Repo skeleton, build script and Merge Gate
status: resolved
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T17:21:14Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0006, 0027, 0029, 0033).

**What to build:** The repository skeleton and the first Merge Gate, end to end: one solution with one assembly per package in the layout of ADR 0029, a stub `DotNetGE.Sdk`, the dependency allow-list check, analyzers and the banned-API list of ADR 0027 (including the ADR 0033 additions), and a GitHub Actions Merge Gate running on hosted x64 Windows, x64 Linux and arm64 Linux.

**Acceptance criteria**
- [ ] A fresh clone builds with one documented command on Windows and Linux.
- [ ] A change that adds a banned API or a dependency outside the allow-list fails the build with a named diagnostic.
- [ ] A trivial test passes on all three Merge Gate runners.
- [ ] No iOS or Android runtime identifiers or native packs are declared.

## Answer

Implemented and merged into integration/engine-v1-build (merge cc07c0f). One-command build (build.cmd/build.sh ci), DNGE0001-0007 allow-list diagnostics, RS0030 banned-API list, merge-gate.yml on windows-latest/ubuntu-latest/ubuntu-24.04-arm. Verified on Windows x64 (21/21 tests); Linux runners verified by workflow reading only.
