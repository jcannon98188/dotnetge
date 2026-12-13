---
kind: ticket
title: Repo and solution layout
status: open
type: grilling
blocked_by: [27, 28, 30, 36]
created: 2026-12-11
updated: 2026-12-11
---

## Question

Decide the repository and solution layout once the packages are known.

Questions to settle:
- The package and project list: core, the binding generator, the SDL3 asset packages (ADR 0007), the Backend packages (ADR 0008), the Shader Compiler with its MSBuild task and the reflection source generator (ADR 0009), the optional 2D, 3D and GUI Renderer packages (ADRs 0010 and 0012), the particle package (ADR 0014), the shared text package with its Unicode-data and CLDR source generators (ADR 0015), the separate Debug UI package, the networking package, and the audio and physics packages once decided.
- Dependency rules between packages, and how they are enforced.
- Where tests, spikes, samples and generated code live, and how a solution builds on Windows and Linux.
- How out-of-tree Backends and Platform Layers build against the repo.
- Layout choices that suit agent-built work: small projects, fast incremental builds, clear ownership boundaries.
