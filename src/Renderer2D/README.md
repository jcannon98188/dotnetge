# DotNetGE.Renderer2D

The 2D Renderer.

- Layer: `src/` (runtime).
- ADRs: 0010, 0011, 0023 (see `docs/adr/`).
- Target: net11.0.
- Implemented (engine-v1-build/21): the sprite renderer, an ordinary Render System over the shared foundation (ADR 0010).
  - `SpriteBatcher` is the pure part: for one camera it culls (render layer mask, the four clip planes, a zero alpha, no image), sorts (sort layer, then far before near, then Entity) and breaks the result into batches at each atlas page change, as 112-byte `SpriteInstance`s. `SpriteCameraView` and `SpriteBatcher.ClipMatrix` give a camera's clip matrix, remapped into its viewport (ADR 0011: right-handed, Y up, the camera looks down -Z, screen pixels start top-left).
  - `SpriteRenderer` records the frame through the RHI: per camera in `Camera.Order` one render pass that clears (a camera that clears and covers the whole target) or loads, then one instanced draw of six vertices per batch with straight alpha blending and no depth. All sprites of a frame share one storage buffer and each camera's matrix sits at a 256-byte slot of one uniform buffer, bound with a dynamic offset; page bind groups are made once and kept (released after 120 idle frames). `SpriteShader` carries the WGSL.
  - `SpriteSystems.Create` returns the Render System: it reads the Cameras, Sprites and Transforms of the World, blends `Interpolated` sprites between their last two Fixed Updates by the Interpolation Alpha, and draws into the target the caller gives it. `SpriteSystems.Gather` is the reading half, for Cases and tools.
  - Not here yet: 9-slice drawing (the borders are carried as data), Y-sorting, a camera render-target asset (the target is supplied by a callback), a viewport clear for a camera over part of the target (the RHI has no scissor), and sprite pages baked as block-compressed textures (the RHI has no BC formats, so the loader reports the page's format).
  - The shader is handed to the renderer as a `ShaderModuleDescriptor`: precompiling engine shaders (ADR 0009) is not wired up yet, so a Game or a test compiles `SpriteShader.Wgsl` with the managed compiler.
- Tests: `tests/DotNetGE.Renderer2D.Cases` (CoreCLR, NativeAOT and Mono WASM) takes the batcher by value and the renderer through the command stream the null Backend records. The pixels are checked by the Vulkan image Cases in `tests/DotNetGE.Images.Cases`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Graphics`
