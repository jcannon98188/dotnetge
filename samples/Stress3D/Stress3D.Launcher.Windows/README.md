# Stress3D.Launcher.Windows

The desktop Launcher of the 3D stress demo for Windows (ADR 0029, ADR 0044, showcase-demos ticket 14): the Game on the SDL3 desktop Platform Layer, drawn live, published with NativeAOT.

- Role: `<Name>.Launcher.Windows`. `Program` opens the layer's window, makes the Backend and the Graphics Service that present to it (Vulkan, or Direct3D 12 with `--backend d3d12`; `--adapter <name>` picks the GPU), hands the Game the `StressScreen` of `Stress3D.Presentation` and steps until the window is closed. Up, Right or Space step the scale up a level and Down or Left step it down. `--level N` starts on a level, `--size WxH` sizes the window, `--driver <sdl video driver>`, `--title <text>` and `--frames <n>` are as in Crate Dash (with `--frames` it prints `stress-3d: ran N Frames, level L (I instances, C characters), tick T, E Entities`, then what was drawn, and exits). On a machine with no adapter for the Backend the Game runs without drawing and says so.
- `--bench [--hold N] [--warm N]` is the measurement: it steps up the levels, warms each for `--warm` Frames and holds it for `--hold` Frames, and prints a table (instances, characters, draw calls, mean, median, 95th percentile and worst Frame time, and the allocation of a Frame), the level at which the budget first broke and whether the target level held, with the adapter and the Backend. Run it on a machine that is not busy: the numbers it prints are what the machine did, and the ADR states the machine and its load.
- `--driver dummy` has no window to present to, so it runs without drawing: that is how the `stress-3d` lane smoke-tests the published program on a machine with no display. The picture is proved by the Cases of `tests/DotNetGE.Images.Cases` and by looking at a window; CI cannot open a real one.
- The `stress-3d` lane of `eng/Build` publishes it with `-p:PublishNativeAot=true -r win-x64` and runs it with `--driver dummy --frames 120 --level 3`. The SDL3 library is copied next to it by `eng/Sdl3Native.targets`.
- `Stress3D.Launcher.Linux` compiles this project's `Program.cs`.
- Ships: no, repo-only. Its published build goes into the sample's release-candidate archive.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Platform.Desktop`, `DotNetGE.Rhi`, `DotNetGE.Rhi.D3D12`, `DotNetGE.Rhi.Vulkan`, `Stress3D.Game`, `Stress3D.Presentation`
