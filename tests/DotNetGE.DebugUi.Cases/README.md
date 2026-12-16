# DotNetGE.DebugUi.Cases

The Debug UI's suite: the immediate-mode service, its input routing and its built-in panels, tested through the public API only.

- Role: ADR 0020's portable Cases on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.DebugUi.Cases.Host` and `.Host.Wasm`). The hosts publish in Release, where `DotNetGE.DebugUi` is compiled out, so this project compiles the Debug UI's source itself with `DOTNETGE_DEBUGUI` defined (and `CS0436` quiet, for the shared `UnstableApiAttribute`). That a Release build really has no Debug UI is the business of `tests/DotNetGE.DebugUi.Tests`.
- Covers: windows (default and given places, heights from rows, collapsed to the title bar, clipping, the draw order, display scale), hidden until F3 and toggled by it, drags by the title bar, collapse by a click, buttons, what the overlay consumes and what it lets through to the Game and the router behind it (including the release of a consumed press), the Frame time panel, the World inspector and the Entity browser (paging, selection, every field kind's value), and `Attach` in a running headless Game with scripted input.
- The `DebugRig` runs a headless 50 Hz Game with the service attached and scripts events on the layer's virtual clock, so every Case is deterministic.
- Not covered here: pixels. The Vulkan image Cases (`tests/DotNetGE.Images.Cases`) draw the panels with the GUI Renderer and compare the picture with a golden.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `DebugUi`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Gui.Renderer`, `DotNetGE.Platform.Headless`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
