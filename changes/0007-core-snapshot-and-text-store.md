---
kind: feature
packages: DotNetGE.Core
---
`DotNetGE.Core` adds `World.TakeSnapshot` and `World.Restore` (the `Snapshot` type): a byte-level, session-local capture of one World, Entity slots, chunks and text store included, from which a restored World continues identically to an uninterrupted run. It is not a save format. It also adds the World-owned text store (`World.Text`, `TextStore`, `TextValue`, `TextSpan`): Components stay unmanaged and hold a 64-bit generational `TextHandle`; a stale handle throws `StaleTextHandleException` instead of reading another text. `World.SweepText` frees texts nothing refers to, found through the generated `ComponentDescriptor.TextHandleOffsets` (the Component generator reports `DNGECO006` for a `TextHandle` it cannot locate, such as an auto-property), and `Game.Frame` runs it at the Frame boundary once `TextStore.IsSweepDue`.
