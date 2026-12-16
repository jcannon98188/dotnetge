# DotNetGE.Images.Cases.Host

A thin executable that runs the image Cases through `CaseHost`: `dotnet run` on CoreCLR. It advertises the `images.vulkan` capability when the machine lists a Vulkan 1.3 adapter, and the Cases run on that adapter through the Vulkan Backend.

- Role: the CoreCLR host of the first-pixels image tests (ADR 0020, ADR 0027). There is no NativeAOT or WASM host: Vulkan needs a native driver and the Shader Compiler is build and dev tooling.
- Adapter: the software adapter (Mesa lavapipe) when there is one, the first adapter otherwise. `DOTNETGE_IMAGE_ADAPTER` chooses: `software`, `hardware`, or an exact adapter name.
- Without a Vulkan 1.3 adapter it says so and skips every Case. `DOTNETGE_REQUIRE_VULKAN=1` makes a missing adapter a failure; CI sets it on the jobs that install a software adapter.
- `dotnet run --project tests/DotNetGE.Images.Cases.Host -- record-goldens` regenerates the goldens on the chosen adapter. It is the only writer of a golden; prefer running it with `DOTNETGE_IMAGE_ADAPTER=software`.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Images.Cases`, `DotNetGE.Testing.Cases`
