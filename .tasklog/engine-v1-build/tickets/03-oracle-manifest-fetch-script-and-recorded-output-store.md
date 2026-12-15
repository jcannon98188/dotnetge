---
kind: ticket
title: Oracle manifest, fetch script and recorded-output store
status: resolved
blocked_by: [2]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T17:52:15Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0020, 0029).

**What to build:** The Oracle infrastructure: the repo manifest naming each native Oracle by tool, version, source and SHA-256; one managed fetch script into a git-ignored cache; the Recorded Oracle Output store with its regeneration tool and drift check; tolerance files with the tighten-freely / loosen-with-reason rule; seed logging with a one-line rerun command; and the hash-pinned store for corpora above about 1 MB (no Git LFS).

**Acceptance criteria**
- [ ] The fetch script downloads and hash-verifies at least one real Oracle from the manifest.
- [ ] A test needing a missing Oracle is skipped loudly on a dev machine and fails in CI.
- [ ] A recorded output drifting from the live Oracle fails the scheduled drift check.
- [ ] A failing random test prints a one-line command that reruns its seed.

## Answer

Merged into integration/engine-v1-build (4b40bf7). Oracle manifest, `oracles fetch`/`drift`/`check-tolerances`, OracleCache (skip on dev, fail in CI), recorded-output store, seed logging and rerun command, nightly drift workflow. Verified on win-x64 only. Only two Oracles in the manifest (Unicode word-break corpus, glslang); no linux-arm64 glslang. Not wired: tolerance tightening report, check-tolerances in Merge Gate, auto-issue on drift failure.
