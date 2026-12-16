# DotNetGE.Rhi.D3D12.Host

A thin executable that runs the RHI Conformance Suite against the Direct3D 12 Backend through `RhiConformance.Run`: `dotnet run` on CoreCLR. It advertises the capability tags the Backend earns (`rhi.api-semantics` and `rhi.results`), so the result Cases (clears, copies, compute with readback, every Baseline format and Limit) run on the first Direct3D 12 adapter, or on the one `DOTNETGE_D3D12_ADAPTER` names (WARP is "Microsoft Basic Render Driver").

- Role: the CoreCLR host of the Direct3D 12 Backend's conformance run (ADR 0020, ADR 0008). There is no NativeAOT or WASM host: Direct3D 12 is a Windows system library.
- Without Direct3D 12 it says so and runs only the Cases that need no Backend (the rest are skipped). `DOTNETGE_REQUIRE_D3D12=1` makes a missing adapter a failure; the Windows CI lane sets it.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Rhi`, `DotNetGE.Rhi.D3D12`
