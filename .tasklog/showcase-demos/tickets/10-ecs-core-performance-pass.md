---
kind: ticket
title: ECS core performance pass
status: claimed
claimed_by: implementer-10
blocked_by: [1, 15]
tags: [ready-for-agent, perf]
created: 2026-12-16
updated: 2026-12-18T02:09:27Z
---

## Question

Parent spec: `showcase-demos/spec`; uses the baseline from ticket 1.

**What to build:** A measured performance pass over the ECS core (`src/Core`, `src/Core.Generators/SystemGenerator.cs`): query iteration, archetype and chunk layout, Command application, change detection, Snapshot and World-hash cost, and the generated System loops. Profile first, change only what the baseline shows, and keep determinism: Snapshots, hashes and Recordings must stay bit-identical unless a change is recorded with its reason.

**Acceptance criteria**
- [ ] Every change cites the baseline number it targets and reports before and after on the same hardware, with noise quantified.
- [ ] Hot-path allocations per frame are zero in the baseline scenes, asserted in a Case.
- [ ] All existing Cases, Snapshot hashes and Recordings still pass without re-recording, or each re-record has a recorded reason.
- [ ] Changes that did not help are listed as tried and reverted.
