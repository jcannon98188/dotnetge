# DotNetGE.Bindings.D3D12.Tests

Tests of the hand-written Direct3D 12 and DXGI bindings.

- Role: CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0007, ADR 0020).
- What they check: every struct the D3D12 Backend uses against the size and field offsets the Windows SDK headers give it on x64, and the COM interfaces through a WARP device (vtable slots, argument order, the buffer copy path, descriptor heaps and views, root signature serialisation, copyable footprints), so a wrong slot or layout fails here and not as a crash in the Backend.
- Without `d3d12.dll` (not Windows) the WARP tests are inconclusive; the layout tests always run.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Bindings.D3D12`, `MSTest`
