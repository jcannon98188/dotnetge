# DotNetGE.FrameBench.Cases.Host

A thin executable with two jobs: it runs the frame-bench Cases through `CaseHost` (`dotnet run`), and with the argument `bench` it runs the harness itself and writes a result (`build.cmd frame-bench` does this in Release).

- Role: the CoreCLR host of the frame-time harness (showcase-demos/01, ADR 0027). There is no NativeAOT or WASM host: the scenes need a native GPU driver.
- Cases: it advertises `framebench.vulkan` and `framebench.d3d12` for each Backend with an adapter, prints the `Image adapter: NAME (Kind).` lines the Hardware Lane reads, and honours `DOTNETGE_REQUIRE_VULKAN=1` and `DOTNETGE_REQUIRE_D3D12=1`. `DOTNETGE_IMAGE_ADAPTER` picks `software`, `hardware` or an exact adapter name, as for the Images Cases.
- `bench`: `--out FILE` (JSON), `--markdown FILE`, `--scenes a,b`, `--backends vulkan,d3d12`, `--frames N`, `--warmup N`, `--warmup-ms N`, `--repeats N`, `--commit SHA`, `--load TEXT` (what else the machine was doing) and `--quick` (few frames, for a smoke run, never stored). The result carries the hardware identity of every adapter it ran on, and the frame-bench lane reports a software adapter in a stored result as a finding.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.FrameBench.Cases`, `DotNetGE.Testing.Cases`
