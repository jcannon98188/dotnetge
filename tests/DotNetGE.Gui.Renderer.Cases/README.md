# DotNetGE.Gui.Renderer.Cases

The GUI Renderer's suite: the draw-command list by value and the renderer through the command stream of the null Backend, tested through the public API only.

- Role: ADR 0020's "Renderer logic on the null Backend, asserted on the recorded Command Stream", on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Gui.Renderer.Cases.Host` and `.Host.Wasm`).
- Covers: `GuiDrawList` (the look of each state and its precedence, tint and opacity inherited by a subtree, a Style by id and the fallback for an unknown one, Theme swap, borders, slider, toggle and scroll bar shapes, Scroll Area clipping and culling, hidden subtrees, root and sibling order, display and root scale, text placement, images, and text runs that carry their string as a literal) over trees laid out by the real layout pass, with colours chosen so a command says which look drew it; `GuiRenderer` through the passes, binds, draws and buffer writes it records (load or clear, batching by texture, quads cut with their texture coordinates by a clip, what is not drawn, buffer growth, the glyph page uploaded once, a small glyph budget spread over frames, `Dispose`); and `GuiSystems` (including the `IGuiCommandSource`s it draws after the tree).
- The atlases are real: PNGs made in memory are packed and baked by the Content Build and loaded by the sprite loaders (`SpriteRig`, linked from `tests/DotNetGE.Graphics.Cases`). The text Cases use Lato from the Oracle cache (embedded when `oracles fetch` has run; a missing font skips them locally and fails them in CI).
- Tolerances: `tolerances.json`, each with its reason (DNGE0024 rejects a tolerance of 0).
- Not covered here: pixels. The Vulkan image Cases (`tests/DotNetGE.Images.Cases`) draw a GUI scene on a software adapter and compare it with a golden.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `GuiRenderer`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Gui`, `DotNetGE.Gui.Renderer`, `DotNetGE.Platform.Headless`, `DotNetGE.Rhi`, `DotNetGE.Rhi.Null`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
