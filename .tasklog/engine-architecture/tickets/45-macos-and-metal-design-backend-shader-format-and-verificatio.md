---
kind: ticket
title: "macOS and Metal design: Backend, shader format and verification without a Mac"
status: resolved
type: grilling
blocked_by: [43]
tags: [macos, metal]
created: 2026-12-15
updated: 2026-12-15T16:38:07Z
---

## Question

Decide how macOS and Metal are designed for, given that V1 neither builds nor tests them and nobody on the project has a Mac.

Questions to settle:
- The Metal Backend approach behind ADR 0008's Backend SPI: how managed code reaches Metal (binding method and where the bindings come from under ADR 0007's own-generator rule), and what the Backend SPI or the RHI would need to change, if anything.
- The MSL shader format and blob form (text or `.metallib`), where the Shader Compiler's MSL backend sits in ADR 0009's pipeline, and how an MSL-incapable gap in WGSL or in the Features of ADR 0022 would be handled.
- The macOS Platform Layer: SDL3's Metal view and main-thread needs against ADR 0016 and ADR 0007.
- How a macOS design is kept honest without a Mac: which checks can run on hosted runners (ADR 0027), what stays unverified, and what the Conformance Suites (ADR 0020) must already cover so a contributor with a Mac can run them.
- Distribution facts that affect the design (signing, notarisation) only as far as they constrain it.

Out of scope: building any of it in V1, and iOS specifics (the mobile and console review).

Blocked by the Metal and macOS facts research ticket.

## Answer

Decided in ADR 0032. Apple silicon only (osx-arm64, Apple7+). A Metal Backend implements the unchanged Backend SPI through our own generator fed by a hand-curated Objective-C/Metal subset (objc_msgSend function pointers, block trampolines), with no third-party Metal package and no Apple SDK header parsing. Bind groups lower to flat per-stage slots with one reserved sizes slot per stage; the Metal Backend caps its own Limits; each Command Encoder is one MTLCommandBuffer. Shader Modules for Metal are MSL text compiled on the device with safe math; the MSL backend always emits bounds clamping and workgroup zero-init; MSL joins ADR 0022's Feature-listing rule. The Metal capability attribute lists only documented or verified Features (float32-blendable, rg11b10ufloat-renderable and clip-distances omitted until a Mac proves them). The SDL3 layer creates the Metal view and the Surface carries a CAMetalLayer (no window flag needed). Verification: no Apple toolchain on non-Apple hardware in CI; MSL validity gated only in the Mac Lane, a contributor-run, evidence-only eng/Build lane that becomes a nightly non-blocking hosted arm64 lane once macOS is built; V1 has no macOS lane and builds nothing for macOS. Distribution is docs only (NativeAOT built on a Mac, authors re-sign SDL3 with their own identity, no library-validation entitlement). ADRs 0007, 0008, 0009, 0016, 0022 and 0027 amended; GLOSSARY.md gains Metal Backend and Mac Lane.
