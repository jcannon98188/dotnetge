---
kind: ticket
title: Case model and runner
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [1]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T17:21:16Z
---

## Question

Parent spec: `engine-architecture/spec` (ADR 0020).

**What to build:** The engine-owned, reflection-free test Case model: `Testing.Cases` with a Case (name, capability tags, delegate), a source-generated registry, a minimal runner that executes on any host and reports NDJSON, dev-only converters to TRX and JUnit XML, a generated adapter exposing Cases to the standard framework on CoreCLR, and a small own assertion API.

**Acceptance criteria**
- [ ] One Case runs green on CoreCLR, a NativeAOT executable and Mono WASM.
- [ ] CI checks the expected Case count so a silently missed Case fails the run.
- [ ] NDJSON output converts to valid TRX and JUnit XML.
- [ ] Source-generated registry has a golden generated-source test.
