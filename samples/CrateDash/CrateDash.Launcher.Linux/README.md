# CrateDash.Launcher.Linux

The desktop Launcher of Crate Dash for Linux (ADR 0029): the same code as `CrateDash.Launcher.Windows` (it compiles that project's `Program.cs`), published with NativeAOT for `linux-x64` and `linux-arm64`.

- Role: `<Name>.Launcher.Linux`. See the Windows Launcher's README for the options and what the `crate-dash` lane runs.
- The SDL3 library is built from the pinned source and copied next to the Launcher on a linux-x64 host (`eng/Sdl3Native.targets`). On linux-arm64 the build has none, so the lane publishes and archives the Launcher but does not run it.
- Ships: no, repo-only. Its published build goes into the sample's release-candidate archive (a tarball, which keeps the executable bit).
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `CrateDash.Game`, `DotNetGE.Platform.Desktop`
