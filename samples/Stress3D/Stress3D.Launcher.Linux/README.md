# Stress3D.Launcher.Linux

The desktop Launcher of the 3D stress demo for Linux (ADR 0029, ADR 0044, showcase-demos ticket 14): the same program as `Stress3D.Launcher.Windows`, whose `Program.cs` this project compiles, published with NativeAOT for the Linux runtime identifier.

- Role: `<Name>.Launcher.Linux`. See the Windows Launcher's README for what it does and its arguments.
- Unverified: no Linux build has been run with a window or a GPU. The `stress-3d` lane publishes it on a Linux host and runs it on SDL's dummy driver where the SDL3 library is available (ADR 0007).
- Ships: no, repo-only. Its published build goes into the sample's release-candidate archive.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Platform.Desktop`, `DotNetGE.Rhi`, `DotNetGE.Rhi.D3D12`, `DotNetGE.Rhi.Vulkan`, `Stress3D.Game`, `Stress3D.Presentation`
