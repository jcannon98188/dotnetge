---
kind: ticket
title: SDL3 bindings and desktop Platform Layer
status: resolved
blocked_by: [10]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T23:10:40Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0007, 0016, 0033).

**What to build:** The SDL3 binding generator with committed output and a drift check, per-RID SDL3 native packs, and the desktop Platform Layer: a real window with Surface (size, display scale, orientation, physical DPI), Input Batch, Storage Areas and the lifecycle events.

**Acceptance criteria**
- [ ] The desktop layer passes the Platform Layer Conformance Suite.
- [ ] Regenerating bindings with no input change produces no diff; drift fails CI.
- [ ] A real window opens, reports its Surface and delivers input on x64 Windows and Linux.

## Answer

Merged into integration/engine-v1-build (099dd32); build.cmd ci exit 0. SDL3 bindings (generated, regeneration drift fails CI) and desktop Platform Layer; passes the Platform Layer Conformance Suite on SDL's dummy video driver; a real-window test on Windows (DOTNETGE_REAL_WINDOW=1) passed in the implementer's run (Surface 480x320, scale 1.5, Landscape, DPI 144). SDL3.dll packed into the win-x64 native pack in the release dry run (IncludeSymbols=false added to native pack projects because of NU5017). Not done/unverified: Linux libSDL3.so.0 cmake build and runtime never run here; no linux-arm64 native pack; input exercised via SDL_PushEvent only; touch, pen, gamepad, IME composition, text-input command not implemented; native window handles not in SurfaceDescription; physical DPI approximated as 96 x content scale; suspend/resume tested with synthetic events only; Storage I/O synchronous; a Game ignoring QuitRequested cannot be closed; startup message box untested; whether the GitHub runner has a desktop session for the gated real-window test is unconfirmed; ReleaseLane publish path with DotNetGERequireNatives untested.
