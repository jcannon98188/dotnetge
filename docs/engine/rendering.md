# Rendering

[ADR 0008](../adr/0008-rhi-shaped-like-webgpu-over-our-own-backends.md) (the RHI), [ADR 0009](../adr/0009-shaders-are-wgsl-compiled-by-our-own-managed-compiler.md) (shaders), [ADR 0010](../adr/0010-rendering-is-a-shared-foundation-with-separate-2d-and-3d-renderers.md) (a shared foundation with separate 2D and 3D Renderers), [ADR 0011](../adr/0011-one-3d-capable-transform-family-serves-2d-and-3d.md) (one Transform family), [ADR 0022](../adr/0022-requirements-are-assembly-attributes-merged-by-one-generator-and-checked-at-build-time-and-start-up.md) (Requirements) and [ADR 0033](../adr/0033-mobile-and-console-are-designed-for-through-an-append-only-lifecycle-and-surface-contract-with-no-mobile-code-in-v1.md) (the Surface contract) govern this area. Rendering is optional: a Game that never adds a Graphics Service draws nothing, which is how the headless Platform Layer and the dedicated Server run.

```mermaid
flowchart TD
    GM["Game Module's Render Phase Systems"]
    R["Renderers: Renderer2D, Renderer3D, Gui.Renderer, Particles"]
    GS["Graphics Service (Graphics)"]
    RHI["RHI: Device, Queue, Command Encoders, validation"]
    BE["Backend SPI (IBackend)"]
    VK["Rhi.Vulkan"]
    DX["Rhi.D3D12"]
    WG["Rhi.WebGpu"]
    NL["Rhi.Null"]
    SW["Swapchain on a window"]
    CV["Browser canvas, via the Command Stream and a JS executor"]

    GM --> R
    R --> GS
    GS --> RHI
    RHI --> BE
    BE --> VK
    BE --> DX
    BE --> WG
    BE --> NL
    VK --> SW
    DX --> SW
    WG --> CV
```

## The RHI

`DotNetGE.Rhi` is a graphics API shaped like WebGPU, with our own Backends underneath it. It holds:

- `Device`, `Queue` and single-use `CommandEncoder`s with render and compute pass encoders, and resource creation. Handles are 64-bit and generational, and destruction is deferred until the GPU has finished with the resource.
- A **Baseline** of `Limits`, so a Game can rely on a fixed minimum on every Backend.
- A managed **validation layer** with named `ValidationError`s that checks every call before a Backend sees it. A Backend receives only valid work.
- The **Backend SPI**: `IBackend` and `IBackendEncoder`. A Backend that can present to a window also implements `IPresentingBackend`.
- The closed, append-only `Feature` and `Limit` enums and the assembly attributes `RequireFeature`, `RequireLimit` and `BackendFeatures` ([ADR 0022](../adr/0022-requirements-are-assembly-attributes-merged-by-one-generator-and-checked-at-build-time-and-start-up.md)).
- A sampled-texture binding declares a `TextureSampleType` (`Float`, `UnfilterableFloat` or `Depth`), and the BC texture formats are the optional Feature `texture-compression-bc`; `TextureLoader` and `SpriteAtlasLoader` upload baked BC blocks where a Device has it and decode them to RGBA8, RG8 or R8 where it has not ([ADR 0040](../adr/0040-a-sampled-texture-binding-declares-its-sample-type-and-bc-textures-are-an-optional-feature-that-a-device-without-it-gets-decoded.md)).

`Rhi.CommandStream` is the packed binary encoding of recorded work, used between the managed side and the browser's JavaScript executor and by tests that decode what a Renderer recorded.

## Backends

| Backend | Platform | Notes |
| --- | --- | --- |
| `Rhi.Vulkan` | Windows and Linux | The reference Backend. Requires Vulkan 1.3 (dynamic rendering, synchronization2). Presents through a swapchain on a Win32, Xlib or Wayland window. Loads the Vulkan loader at run time and names every place it looked if it fails. The Merge Gate runs it on Mesa lavapipe. |
| `Rhi.D3D12` | Windows | Consumes DXIL produced by our own compiler. It is not the Windows default: `D3D12Policy.IsWindowsDefaultBackend` is `const false`, and a Case holds it there until the managed DXIL backend passes the validator on both OSes ([ADR 0009](../adr/0009-shaders-are-wgsl-compiled-by-our-own-managed-compiler.md)). Presents with a flip-model DXGI swapchain. The Windows CI lane requires it (WARP). |
| `Rhi.WebGpu` | Browser | Records the Frame as a Command Stream, hands it to an `IGpuExecutor`, and a JavaScript executor replays it on the browser's WebGPU device. Everything WebGPU answers later (pipeline readiness, readbacks, errors, device loss) returns as Completion Records. Takes WGSL source rather than compiled shaders. |
| `Rhi.Null` | Everywhere | Accepts every call, draws nothing and records each Frame's Command Stream so tests can assert on it. It can also impersonate any adapter profile, which is how every start-up Reason Code is tested. |

Each Backend passes the Backend Conformance Suite (`DotNetGE.Conformance.Rhi`), hosted by a `tests/DotNetGE.Rhi.<name>.Host` program and an MSTest project; the suite skips on a machine without an adapter unless `DOTNETGE_REQUIRE_VULKAN=1` or `DOTNETGE_REQUIRE_D3D12=1` is set, as CI sets them.

Metal and mobile Backends have no code. [ADR 0032](../adr/0032-macos-and-metal-are-designed-for-as-an-apple-silicon-backend-with-text-msl-and-an-evidence-only-mac-lane.md) and [ADR 0033](../adr/0033-mobile-and-console-are-designed-for-through-an-append-only-lifecycle-and-surface-contract-with-no-mobile-code-in-v1.md) design the contract so they can be added; DNGE0007 forbids iOS and Android in this repository for now.

## Start-up check and Requirements

A Game states what it needs with assembly attributes, and `Launcher.Generators` merges those of every referenced assembly into one `RequirementSet` (`GeneratedRequirements.Merged`), and writes the Boot Manifest JSON a browser build ships (`GeneratedRequirements.BootManifestJson`). At run time `StartupCheck.Select` takes the merged set and a Backend's adapter list, drops every adapter that fails a Requirement, ranks the rest (discrete, integrated, then software) and returns the choice or a Reason Code that says why none qualified. At build time the generator also checks each required Feature against the `BackendFeatures` of every linked Backend, so a Feature no linked Backend publishes is the error `DNGELG001` (and an unknown `TextureCompression` value is `DNGELG002`). Limits are checked only at start-up. A Shader's `#require` does not yet join the required set.

## Shaders

[ADR 0009](../adr/0009-shaders-are-wgsl-compiled-by-our-own-managed-compiler.md). Shaders are written in WGSL and compiled by a managed compiler of ours, never by a native tool at run time.

```mermaid
flowchart LR
    SRC["WGSL source (game or engine)"]
    PRE["ShaderBuilder: preprocess (#import, #require, #variant, #if)"]
    CMP["WgslCompiler: lex, parse, check, lower to typed IR"]
    SPV["SpirvBackend: SPIR-V per Variant"]
    DXIL["DxilBackend: DXIL container per entry point"]
    VKB["Rhi.Vulkan"]
    DXB["Rhi.D3D12"]
    WGB["Rhi.WebGpu"]

    SRC --> PRE --> CMP
    CMP --> SPV --> VKB
    CMP --> DXIL --> DXB
    SRC -- "WGSL source passes through" --> WGB
```

- `tools/Shaders.Compiler` (`DotNetGE.Shaders.Compiler`) lexes, parses, type-checks and lowers WGSL to a typed IR and reports rejections as `ShaderDiagnostic`s with stable codes. `ShaderBuilder.Build` adds the preprocessor and the **Shader Variants** and emits SPIR-V and DXIL. It runs on CoreCLR only, as build and development tooling, and never links into a shipped Game.
- A construct the backends do not lower is a `WGSL7xxx` error (for example `f16`, subgroup operations and `texture_external`), so the supported subset is narrower than the WGSL specification.
- `tools/Shaders.Build` is a reflection generator (`DNGESG001`, `DNGESG002`) that turns the compiler's reflection into typed C# bind-group descriptions.
- Engine shaders are compiled at engine build time by `tools/Tools.EngineShaders` into the `EngineShaders` package, and a Game asks for them with `EngineShaderModules.Get(EngineShader, Device)`, so the Game needs no shader tooling to use the engine's Renderers. A shader is also an Asset (`ShaderAsset`, `ShaderAssetLoader`) whose Shader Variants are chosen by the Features the Device has.
- The WebGPU Backend takes the WGSL source and the browser compiles it. The DXIL backend is validated against `dxc` on the parts it derives, and its output is not yet the default on Windows.

Not built: an MSBuild task that compiles a game's own shaders, so a game currently reaches the compiler through the dev launcher or the build tools rather than from its project file.

## The Graphics Service

`DotNetGE.Graphics` holds what every Renderer shares.

- **`GraphicsService`** owns presentation of the Surface. It presents to a swapchain when the Device can, or draws to an offscreen backbuffer when `GraphicsOptions.PresentToSurface` is false or the Device cannot present (the image Cases use the offscreen mode). It creates `CommandEncoder`s through `CreateCommandEncoder` and submits them in the order they were handed out, which is System order, at the end of the Frame. It recreates the swapchain when the Surface changes, gives no backbuffer in a minimised Frame so nothing draws, and drains every in-flight Frame in the final `Suspending` Frame. It does not dispose the Device or the Backend.
- The Game reaches it through the `IRenderBoundary` seam of `Core`: `Game.Frame` calls `BeginRender(request)` before the Render Phase and `EndRender()` after it, so no Render System presents anything itself. A Launcher makes the service one of the Game's Services:

```csharp
graphics = new GraphicsService(DeviceFactory.Create(backend));
// ...
host.Game.Services.Add(_graphics);
```

- `StartupCheck`, the `Camera` Component and `CameraMath`, the `Sprite` Component, the sprite asset loaders, the glTF loaders (`TextureLoader`, `MaterialLoader`, `MeshLoader`, `ModelLoader`), the shared `TransientTexturePool`, and the `SkinPalettes` table that Animation fills and Renderer3D reads.

A Renderer is ordinary Render Phase Systems. `SpriteSystems.Create`, `MeshSystems.Create`, `GuiSystems` and `ParticleSystems.Create` each have an overload taking the `GraphicsService`, which refuses a Renderer of another Device or one made for a format other than the service's `BackbufferFormat`.

## Renderers

**Renderer2D.** Sprites (batched by `SpriteBatcher`, drawn from `Sprite` Components with a `Camera`), tile maps from Tiled, 2D lights and shadow-casting hulls. Not built yet: 9-slice sprites and Y-sort ordering.

**Renderer3D.** A forward renderer with glTF's metallic-roughness PBR model (Cook-Torrance, GGX), alpha mask and blend, occlusion textures and per-material sampler wrap modes, ambient light, one directional light with a filtered shadow map and up to eight point lights, skinning and morph targets (from the Content Build's glTF skin and animation importers, ADR 0036), culling by frustum and render layer, opaque draws grouped by material and blended draws sorted far to near. Back faces are culled by the pipeline (double-sided materials get a pipeline that does not cull) and the shadow map is a depth texture drawn depth-only with a hardware depth bias (ADR 0035); a material in alpha mask mode casts a cut-out shadow, through a pipeline of its own that samples the material and discards as the lit shader does, while every other material keeps the pipeline that samples nothing (ADR 0038). Identical instances (the same mesh and override material) are drawn by one instanced draw in the lit and the shadow pass, masked or not, over consecutive slots of the frame's object buffer (ADR 0037); blended and deformed (skinned or morphed) draws stay single. Each camera's meshes are lit into an `Rgba16Float` target rented from the Graphics Service's transient-texture pool and resolved over the presentation target by a fullscreen pass that applies `Camera.ExposureStops` (a power of two) and an ACES tone-mapping curve (ADR 0039); the camera's clear colour is not tone mapped, and the 2D Renderer ignores the exposure. Its limits: one shadow map per Frame fitted to the casters, blended draws still write depth, and a blended mesh casts an opaque shadow.

**Gui.Renderer.** Draws the retained GUI and the Debug UI from draw commands, with text from Glyph Atlases.

**Particles.** Described under [Core services](services.md#particles): a compute pass and an instanced draw per Emitter.

The Renderers read the Transform family. An Entity marked `Interpolated` is drawn between its last two Fixed Update transforms by the Interpolation Alpha ([ADR 0011](../adr/0011-one-3d-capable-transform-family-serves-2d-and-3d.md)).

## Presenting to a window

The Surface is the Platform Layer's description of where pixels go: a size, a scale factor, a generation counter and a window handle (or a canvas, in a browser). Each Frame Request carries the current one. When the generation changes, the Graphics Service reconfigures the swapchain through `IPresentingBackend.ConfigureSurface`, which first drains the Frames in flight.

On desktop the Surface is an SDL3 window and Vulkan or D3D12 presents to it. In a browser the WebGPU Backend's `ConfigureSurface` sizes the canvas and its context, and `BindBackbuffer` makes the canvas's current texture the backbuffer handle for the Frame.

## Surface loss and recovery

Losing a Surface is expected and recoverable. A Platform Layer can lose its window or canvas, or shrink it to zero, and the Graphics Service keeps running: a lost or zero-sized Surface presents nothing, and the next Frame with a usable Surface recreates the swapchain. The WebGPU Backend treats a zero size as a lost Surface and recovers on the next non-zero size.

Device loss is different. The Vulkan Backend reports it as a `DeviceLostException` and treats it as fatal; no Device is rebuilt for a running Game today.

## Drawing in Crate Dash

`samples/CrateDash/CrateDash.Presentation` is the sample's presentation half, kept out of the Game Module: a `CrateDashScreen` built from a Graphics Service and a font, whose `Systems` the Launcher adds to the Game (`ExtraSystems = rendering?.Screen.Systems`) so the World, the sparks and the HUD draw in the Render Phase. It bakes its pixel-art atlas in memory at start, so no Launcher carries a content folder. The desktop Launcher chooses the Backend (Vulkan by default, `--backend d3d12` on Windows), and a machine with no adapter runs the Game without drawing and says so. The browser Launcher draws the same Presentation through the WebGPU Backend. See [Writing a game](writing-a-game.md).

## Gaps

- The browser build has been verified on SwiftShader only, not on real GPU adapters or other browsers.
- Backends allocate each resource separately and do not zero-fill new resources; there is no sub-allocator.
- The RHI has no 3D textures or `CopyTextureToTexture` in its v1 surface, and the compressed texture formats ASTC and ETC2 are reserved Features that are not implemented.
- Goldens are recorded on lavapipe, so a different adapter may differ within the stated tolerance but is not compared. The block-texture golden (`bc-textures`) was recorded on an NVIDIA GeForce RTX 2060 SUPER, with Direct3D 12 on WARP agreeing, and has not been run on lavapipe; the browser canvas golden is SwiftShader only.
- BC6H has no RHI format, so a texture baked as BC6H does not load, and the managed BC fallback decodes BC7 mode 6 only, the mode the baker writes (ADR 0040). A Particle burst spawned before a browser has made the Particle pipelines is no longer lost: `Device.IsPipelineReady` and `ParticleRenderer.IsReady` let the Particle Update System wait until the pipelines exist, as the Canvas scene does ([Performance](performance.md)). That wait was held by a Case over the null Backend with a delayed pipeline and has not been run in a browser.
