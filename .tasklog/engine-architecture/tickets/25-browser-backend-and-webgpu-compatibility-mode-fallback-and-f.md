---
kind: ticket
title: "Browser Backend and WebGPU compatibility mode: fallback and Feature requirements"
status: resolved
type: grilling
blocked_by: [20]
created: 2026-12-11
updated: 2026-12-11T19:58:17Z
---

## Question

Decide whether the browser Backend ever falls back to WebGPU compatibility mode, and how engine and game code declare the Features and limits they require. Inputs: the compatibility-mode research ticket's answer (compat is a Chrome 146 opt-in subset that reaches Android GLES 3.1 devices but lowers limits and removes sRGB views, rg32 storage and some WGSL built-ins; Windows D3D11 is not shipped; Firefox and Safari have no compat), the Baseline guarantee in ADR 0008 and the Feature model in ADR 0009.

Questions to settle:
- Is browser V1 core WebGPU only (no compat device, an unsupported-GPU message instead), or does the Backend request a compat adapter when core is missing?
- If compat is supported: does the engine keep one Baseline and have the compat Backend refuse to start when it cannot meet it, or does it define a second, lower baseline that the 2D Renderer targets and the 3D Renderer does not? What does that do to ADR 0008's "every Backend guarantees the Baseline" rule and to Shader Variants?
- How do Renderers, Shaders and game code declare required Features and limits, how is that build-checked (ADR 0009), and what happens at runtime when a required one is missing?
- What the engine tells the player on an unsupported browser or GPU (the browser Platform Layer's start-up path).
- Whether the answer needs an amendment to ADR 0008 or a new ADR.

## Comments

From the particle ticket (ADR 0014): the particle package needs the WebGPU Baseline, including storage buffers in the vertex stage and compute, which compatibility mode cuts or limits. Decide whether Particles are unavailable, degraded or given a different draw path in compat mode.

## Answer

Browser V1 is core WebGPU only. Edits: ADR 0008 (Baseline paragraph and browser Consequences), ADR 0009 (guarantee paragraph), ADR 0014 (particle Consequences); new glossary term Requirement. No new ADR.

- **No compat mode, no second baseline.** The browser Backend requests a core adapter only. Compat mode cannot run the Baseline (lower limits, no sRGB views, no vertex-stage storage buffers) and reaches only Android GLES 3.1 devices core WebGPU misses; Firefox and Safari have no compat, Windows D3D11 is not shipped. The "smaller profile" clause in ADR 0008 is dropped. A compat profile could return only as an explicit Backend profile with its own ADR.
- **Particles:** no compat case. Where the Baseline is unavailable the Game does not start; no degraded or alternative draw path (ADR 0014 amended).
- **Requirements.** Renderers, Shaders and Games declare Requirements: a Feature (required or optional) or a minimum Limit above the Baseline. Feature checks run at build time against what each linked Backend can ever advertise, and at start-up against the actual adapter. An optional Feature is used through an explicit Shader Variant toggle that the Renderer selects at start-up from what the Device reports. Games declare theirs in the launcher configuration next to the linked Backends.
- **Limits** above the Baseline are requested and negotiated, not Features. `Device.Limits` exposes real values; the Backend requests exactly the larger of each declared minimum and the Baseline, not everything the adapter has. Limits cannot be build-checked, so only the start-up check applies. A missing required Feature or too-low Limit fails start-up with a named reason.
- **Unsupported message.** The browser main-thread shim probes `navigator.gpu` and requests the core adapter before the Game starts (same-thread fallback if the worker lacks `navigator.gpu`). On failure it renders a plain built-in message with a reason code: no WebGPU, no suitable adapter, required Feature missing, required Limit too low, device lost. The launcher configuration can override the text or HTML. Software adapters meeting the Baseline are accepted with a dev-only warning, since CI and headless Chromium rely on them.
