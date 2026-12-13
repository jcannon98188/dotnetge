---
kind: ticket
title: Packaging, versioning and API-stability policy
status: open
type: grilling
blocked_by: [40]
created: 2026-12-11
updated: 2026-12-11
---

## Question

Decide how the engine is packaged, versioned and kept stable for the games and out-of-tree code built on it.

Questions to settle:
- How packages are published and versioned (together or independently), and the public-API stability promise for an open-source engine whose API is not yet frozen.
- When the .NET baseline moves to .NET 12 and the browser to CoreCLR-WASM (ADR 0006), and the SDL3 version-bump policy (ADR 0007).
- The stability policy for the Backend SPI that out-of-tree console and community Backends build against (ADR 0008), and for the Platform Layer interface if it is a public SPI.
- The stability of the lighting WGSL modules each Renderer publishes for the particle package (ADR 0014), and whether and when the text package's internal shaper and atlas-source seams are opened (ADR 0015).
- Deprecation, breaking-change and release-note practice that works with agent contributors.
