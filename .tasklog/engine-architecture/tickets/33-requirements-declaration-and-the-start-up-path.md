---
kind: ticket
title: Requirements declaration and the start-up path
status: open
type: grilling
blocked_by: [27]
created: 2026-12-11
updated: 2026-12-11
---

## Question

Detail the Requirement model decided for the browser Backend (ADR 0008 as amended): Renderers, Shaders and Games declare required or optional Features and minimum Limits, checked at build time against what each linked Backend can advertise and at start-up against the actual adapter.

Questions to settle:
- The declaration syntax in the launcher configuration, and how Renderers and engine packages publish their own Requirements.
- The Feature and Limit lists V1 exposes, and what the Baseline-versus-Feature split is for each.
- How a Shader declares optional Features and how the Renderer selects the Shader Variant at start-up (ADR 0009).
- The reason-code set, and how start-up failure surfaces on each Platform Layer: the browser shim's overridable message, and what the desktop layers and the headless layer do.
- How this interacts with device loss, which stays fatal in V1 (ADR 0008).
