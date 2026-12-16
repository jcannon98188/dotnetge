# DotNetGE.Conformance.Rhi

The Backend SPI Conformance Suite.

- Layer: `src/` (runtime).
- ADRs: 0020, 0030 (see `docs/adr/`).
- Target: net11.0.
- Ships: yes, as a package, so an out-of-tree Backend can run the suite against itself with `RhiConformance.Run(args, () => new MyBackend(), Console.Out)`.
- Contents: the API-semantics Cases (handle lifetimes and deferred destruction, Queue writes, single-use encoders and passes, bind-layout validation, the validation layer's named diagnostics). Every Case is tagged with a capability: `rhi.api-semantics` for every Backend, the null Backend included; `rhi.results` is for Backends that execute GPU work (`BackendCapabilities.ExecutesGpuWork`), which must also implement `IReadbackBackend`. Its Cases (`ResultsCases`: Queue writes, buffer and texture round trips, a clear, a triangle, a compute dispatch, ordering across Frames) submit work, end the Frame and compare the bytes read back; the null Backend skips them. `rhi.feature.<name>` is reserved for Cases of a Feature a Backend advertises, added by their own tickets.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Rhi`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
