# DotNetGE.Gui

The retained GUI: tree, layout, focus and the GUI Service. No GPU dependency.

- Layer: `src/` (runtime).
- ADRs: 0012, 0020, 0026, 0031 (see `docs/adr/`).
- Target: net11.0.
- Layout (`Layout/`): `LayoutTree` is a tree of integer-handle nodes carrying a `LayoutStyle`, and `Compute` runs a flexbox engine that follows CSS Flexbox Level 1 section 9 (flex-direction, wrap, grow/shrink/basis, gaps, justify/align, baseline, auto margins and the automatic minimum size), `position: relative` and `absolute`, `display: none` and `contents`, `box-sizing`, `aspect-ratio`, percentages and `direction: rtl`. A property is supported only where it behaves exactly as in CSS; the differential Cases in `tests/DotNetGE.Gui.Cases` check that against headless Chromium. Leaves hold a content measure (`ILayoutMeasure`) for text and images. Layout is incremental: a clean subtree under the same constraints is not laid out again.
- Nodes (`Nodes/`): a GUI node is an Entity with small unmanaged Components (`GuiNode`, `GuiBox`, `GuiRect`, `GuiState`, `GuiLook`, `GuiValue`, `GuiText`, `GuiImage`, `GuiScroll`, `GuiRoot`), built with `GuiNodes`. Everything is plain Component data (Theme and Style are ids), so a GUI survives a Snapshot restore. `GuiLayoutPass` lays the roots out in logical units (screen space, origin top-left, Y down) and writes each node's `GuiRect`.
- Input (`Input/`): `GuiRouter` is the Input Router of ADR 0031. It marks the events it handles consumed in the frame's overlay, so game input systems see what is left. Hover, Focus, press Capture and the scroll offsets are Components, so they replay deterministically from a Recording. Tab, Shift+Tab, the arrow keys, Enter and Space (and the directional pad) move Focus and activate; the router emits `GuiEvent`s (`Clicked`, `ValueChanged`, `FocusChanged`; `TextCommitted` and `InputRejected` are defined for the Text Input that arrives with text editing and are not emitted yet).
- Style (`Style/`): a `GuiStyle` is a set of looks, one per state (idle, hovered, pressed, focused, disabled), with a font and padding; a `GuiTheme` groups Styles and gives each role a default; `GuiThemeSet` on the `GuiService` holds the Themes a root can name. A node may name a Style by id (`GuiLook.Style`) and tint or fade itself and its subtree. Themes and Styles are code today, not assets.
- `GuiService` is the Game-facing service: `Systems()` is the layout System, `Attach(game)` takes the Game's Input Service's router so a press the GUI consumes never reaches the Game, `Themes` holds the Themes and `Events` the GUI Events of the Frame.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Sampling`
