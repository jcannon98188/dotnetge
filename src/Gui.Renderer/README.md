# DotNetGE.Gui.Renderer

Draws the retained GUI: the draw-command list of a GUI tree, and the renderer that draws it over the frame.

- Layer: `src/` (runtime).
- ADRs: 0012, 0015, 0020 (see `docs/adr/`).
- Target: net11.0.
- `GuiDrawList.Build` walks the GUI trees of a World (roots by `GuiRoot.Order`, each node's own parts and then its children in sibling order) and returns `GuiDrawCommand`s in physical pixels: solid rectangles (backgrounds, borders, slider and progress fills, toggle marks, scroll bars), image rectangles and text runs, each with the clip of its Scroll Area. A node's look is its Style's visual for its state (disabled, pressed, Focus, hover, idle), chosen from the Theme the root names (`GuiService.Themes`); `GuiLook.Tint` and `Opacity` apply to the node and everything below it. A `GuiTransform` (offset, scale about the node's centre) moves and scales the node and its subtree after layout: rectangles are mapped, and sizes that are not rectangles (border widths, fonts, the scroll bar) follow the smaller axis scale; clips follow too.
- `GuiRenderer` turns the commands into quads in one storage buffer and draws them in order with straight alpha blending, no depth and one pipeline (`GuiShader`, WGSL). The RHI has no scissor, so a clip is applied to the geometry: a clipped quad is cut and its texture coordinates are cut by the same fractions. Draws batch by texture (white, a sprite atlas page, a glyph page).
- Text is laid out by the Text project's cached layout Service from the World's text store, rasterised at the physical size of each command into a bitmap Glyph Atlas with a per-frame budget (`GuiRenderStats.MissingGlyphs` says what a later frame will add), and uploaded a changed row range at a time. Fonts are handed over as bytes in a `GuiFonts` set, by the id a Style names.
- `IGuiCommandSource` is how something that is not a GUI tree draws in the same pass: the Debug UI (ADR 0012) appends its draw commands each frame after the tree's, so they are on top, and `GuiDrawCommand.Literal` carries a text run's string directly instead of a node's text handle (`Wrap` says whether it wraps).
- `GuiSystems.Create` (given the command sources to include) is the Render-phase System that does the whole thing for a World; a Game orders it after the 2D and 3D Renderers.
- Limits for now: bitmap glyphs only (no MTSDF), images are stretched over the node's rectangle (no 9-slice), Themes and Styles are code, not assets.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Graphics`, `DotNetGE.Gui`, `DotNetGE.Text`
