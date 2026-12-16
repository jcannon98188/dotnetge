# CrateDash.Launcher.Windows

The desktop Launcher of Crate Dash for Windows (ADR 0029): the Game on the SDL3 desktop Platform Layer, published with NativeAOT.

- Role: `<Name>.Launcher.Windows`. `Program` parses `--driver <sdl video driver>`, `--title <text>` and `--frames <n>`, attaches the Game to a `DesktopPlatformLayer`, picks the platform's audio Backend and steps at 16 ms until the window is closed (or `--frames` Frames have run, when it prints `crate-dash: ran N Frames, round tick T, E Entities` and exits).
- The `crate-dash` lane of `eng/Build` publishes it with `-p:PublishNativeAot=true -r win-x64` (the NativeAOT switch is conditional so a plain build and restore never need the ILCompiler packs) and runs it with `--driver dummy --frames 120`. The SDL3 library is copied next to it by `eng/Sdl3Native.targets`.
- `CrateDash.Launcher.Linux` compiles this project's `Program.cs`.
- Ships: no, repo-only. Its published build goes into the sample's release-candidate archive.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `CrateDash.Game`, `DotNetGE.Platform.Desktop`
