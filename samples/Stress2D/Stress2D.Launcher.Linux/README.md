# Stress2D.Launcher.Linux

The desktop Launcher of the 2D stress demo for Linux (ADR 0045, showcase-demos/13): the same code as `Stress2D.Launcher.Windows` (it compiles that project's `Program.cs`), published with NativeAOT for `linux-x64` and `linux-arm64`.

- Role: `<Name>.Launcher.Linux`. See the Windows Launcher's README for the options, what it draws and what the `stress-2d` lane runs. Here the Backend is Vulkan (`--backend d3d12` is Windows only, and says so).
- The SDL3 library is built from the pinned source and copied next to the Launcher on a linux-x64 host (`eng/Sdl3Native.targets`). On linux-arm64 the build has none, so the lane publishes and archives the Launcher but does not run it.
- Ships: no, repo-only. Its published build goes into the sample's release-candidate archive (a tarball, which keeps the executable bit).
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `Stress2D.Game`, `Stress2D.Presentation`, `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Platform.Desktop`, `DotNetGE.Platform.Headless`, `DotNetGE.Rhi`, `DotNetGE.Rhi.D3D12`, `DotNetGE.Rhi.Vulkan`
