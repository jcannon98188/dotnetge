# DotNetGE.DebugUi

The immediate-mode Debug UI, compiled out of Release builds.

- Layer: `src/` (runtime).
- ADRs: 0012 (see `docs/adr/`), 0031 (input routing), 0029 (what Release builds carry).
- Target: net11.0.
- What it is: `DebugUiService` is a separate immediate-mode service, not nodes and not Entities. It is a `DotNetGE.Gui.Renderer.IGuiCommandSource`: each Frame its `Append` makes the draw commands of its panels, which the GUI Renderer draws in the same pass as the GUI, on top of it. A panel is a function of a `DebugUiFrame` (`Label`, `Section`, `Button`, `Graph`) that runs every Frame, so nothing is retained but where a window is and whether it is collapsed. `AddDefaultPanels` adds the three the engine ships: Frame time (the last, average and slowest Frame and a bar for each of the last 120), the World inspector (Entity, archetype and text counts and each archetype's Components) and the Entity browser (the Entities a page at a time, and the selected one's Components with every field's value, read from its chunk).
- Input: `Attach(Game)` puts the service's router first in the Input Service's GUI router slot and chains to the router that was there, with what the Debug UI took (a press over a window, a drag by a title bar, a wheel over a window, F3 which shows and hides it) blanked out, so the Game and the GUI never see it. The service starts hidden.
- Release: the source is wrapped in `#if DOTNETGE_DEBUGUI`, which `DotNetGE.Sdk.props` defines in every configuration but Release, so a Release build of this project has no types and its API file is not an analyzer input. `tests/DotNetGE.DebugUi.Tests` builds it in Release and checks that.
- Ships: yes, as `DotNetGE.DebugUi`, an `[unstable]` API (the tier file is `PublicAPI.Unshipped.txt`).
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Gui.Renderer`
