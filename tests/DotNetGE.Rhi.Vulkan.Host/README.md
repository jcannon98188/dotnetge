# DotNetGE.Rhi.Vulkan.Host

A thin executable that runs the RHI Conformance Suite against the Vulkan Backend through `RhiConformance.Run`: `dotnet run` on CoreCLR. It advertises the capability tags the Vulkan Backend earns (`rhi.api-semantics` and `rhi.results`), so the result Cases (clears, copies, compute with readback, every Baseline format and Limit) run on the first Vulkan adapter.

- Role: the CoreCLR host of the Vulkan Backend's conformance run (ADR 0020, ADR 0033). There is no NativeAOT or WASM host: Vulkan needs a native driver.
- Without a Vulkan 1.3 adapter it says so and runs only the Cases that need no Backend (the rest are skipped). `DOTNETGE_REQUIRE_VULKAN=1` makes a missing adapter a failure; CI sets it on jobs that install a software adapter.
- `DOTNETGE_VULKAN_ADAPTER` chooses the adapter: unset means the first one, `software` or `hardware` pick a kind, anything else is an exact adapter name; a request that matches no adapter is a failure. The host prints `Vulkan adapter: <name> (<kind>).`, which the Hardware Lane (`build.cmd hardware`, ADR 0027) reads to prove the run was on a real GPU.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Rhi`, `DotNetGE.Rhi.Vulkan`
