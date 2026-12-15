---
kind: ticket
title: Requirements and start-up path
status: resolved
blocked_by: [6, 15]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T19:19:38Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0008, 0022, 0033).

**What to build:** Requirement assembly attributes, the merge generator, the build-time Feature check against fake Backends, the start-up check with Reason Codes, and the presenter hook for reporting a Start-up Failure.

**Acceptance criteria**
- [ ] A fake Backend lacking a required Feature fails the build-time check with a named diagnostic.
- [ ] Start-up with an unmet Requirement reports the right Reason Code.
- [ ] A fake-adapter Case with ASTC and no BC merges Requirements correctly.

## Answer

Merged into integration/engine-v1-build (24c9849). Assembly-attribute Requirements (BackendFeatures etc.) merged by the Launcher generator with DNGELG001/002 build-time diagnostics and a Boot Manifest const; start-up adapter selection/ranking with Reason Codes, software warning, dev override, StartupFailedException; Graphics.Startup suite 16/16 on CoreCLR/NativeAOT/WASM. Not done: Boot Manifest file for browser Launcher, shader #require, Feature dependency closure, Graphics Service, Worker Host comparison.
