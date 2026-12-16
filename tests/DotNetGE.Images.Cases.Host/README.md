# DotNetGE.Images.Cases.Host

A thin executable that runs the image Cases through `CaseHost`: `dotnet run` on CoreCLR. It advertises the `images.vulkan` capability when the machine lists a Vulkan 1.3 adapter and the `images.d3d12` capability when it lists a Direct3D 12 adapter, and each Case runs on that adapter through its Backend.

- Role: the CoreCLR host of the image tests (ADR 0020, ADR 0027). There is no NativeAOT or WASM host: the Backends need a native driver and the Shader Compiler is build and dev tooling.
- Adapter: the software adapter (Mesa lavapipe, WARP) when there is one, the first adapter otherwise. `DOTNETGE_IMAGE_ADAPTER` chooses: `software`, `hardware`, or an exact adapter name.
- Without an adapter for a Backend it says so and skips that Backend's Cases. `DOTNETGE_REQUIRE_VULKAN=1` and `DOTNETGE_REQUIRE_D3D12=1` make a missing adapter a failure; CI sets the first on the jobs that install a software Vulkan adapter and the second on the Windows job.
- `dotnet run --project tests/DotNetGE.Images.Cases.Host -- record-goldens` regenerates the goldens from the Vulkan Backend on the chosen adapter. It is the only writer of a golden; prefer running it with `DOTNETGE_IMAGE_ADAPTER=software`.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Images.Cases`, `DotNetGE.Testing.Cases`
