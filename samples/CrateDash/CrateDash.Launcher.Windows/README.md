# CrateDash.Launcher.Windows

The desktop Launcher of Crate Dash for Windows (ADR 0029, ticket 59): the Game on the SDL3 desktop Platform Layer, drawn and heard live, published with NativeAOT.

- Role: `<Name>.Launcher.Windows`. `Program` opens the layer's window, makes the Backend and the Graphics Service that present to it (Vulkan, or Direct3D 12 with `--backend d3d12`), hands the Game the `CrateDashScreen` of `CrateDash.Presentation` (the world's sprites, the sparks of a collected crate and the HUD, drawn every Frame), plays the cues through the platform's audio Backend and steps at 16 ms until the window is closed. `--font <ttf>` names the font of the HUD's label (the system's UI font when it is not given); `--until-over` ends the run when the round is over; `--driver <sdl video driver>`, `--title <text>` and `--frames <n>` are as before (with `--frames` or `--until-over` it prints `crate-dash: ran N Frames, round tick T, E Entities`, then the score, the cues and how many Frames were drawn, and exits). On a machine with no adapter for the Backend the Game runs without drawing and says so.
- `--driver dummy` has no window to present to, so it runs without drawing and without a sound device: that is how the `crate-dash` lane smoke-tests the published program, on a machine with no display. The picture itself is proved by the Cases of `tests/DotNetGE.Images.Cases` (Vulkan and Direct3D 12, against a golden) and by looking at a window; CI cannot open a real one.
- The `crate-dash` lane of `eng/Build` publishes it with `-p:PublishNativeAot=true -r win-x64` (the NativeAOT switch is conditional so a plain build and restore never need the ILCompiler packs) and runs it with `--driver dummy --frames 120`. The SDL3 library is copied next to it by `eng/Sdl3Native.targets`.
- `CrateDash.Launcher.Linux` compiles this project's `Program.cs`.
- Ships: no, repo-only. Its published build goes into the sample's release-candidate archive.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `CrateDash.Game`, `CrateDash.Presentation`, `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Platform.Desktop`, `DotNetGE.Rhi`, `DotNetGE.Rhi.D3D12`, `DotNetGE.Rhi.Vulkan`
