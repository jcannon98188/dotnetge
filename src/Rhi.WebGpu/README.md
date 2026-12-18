# DotNetGE.Rhi.WebGpu

The WebGPU Backend (browser family): a Backend whose encoders write a packed Command Stream, and the JavaScript executor that replays it on a `GPUDevice`.

- Layer: `src/` (runtime).
- ADRs: 0006, 0008, 0021 (see `docs/adr/`).
- Target: net11.0.
- `WebGpuBackend` (`[UnstableApi]`) builds one Frame stream per Device submit: the Queue segment, each submitted encoder, the readback requests (they see what the encoders did) and `EndFrame`; large writes go through an upload arena. It hands the stream to an `IGpuExecutor`: `BrowserExecutor` (three `[JSImport]` calls into the `dotnetge-webgpu` module, one per Frame) in a browser, a fake in tests.
- Completion Records (`CompletionRecords`) carry everything WebGPU answers later: pipeline readiness or failure, readback, `FrameDone`, errors and device loss. The Backend drains them at Frame start and never blocks, except in the synchronous mode the conformance host uses (`WebGpuBackendOptions.Synchronous`), where the executor can wait for the GPU.
- `js/` ships beside the assembly (package folder `dotnetge-webgpu`): `executor.mjs` (replays a Frame stream on a device), `completions.mjs` (the record writers), `command-stream.g.mjs` (generated, the decoder) and `gpu-host.mjs` (the same-thread and the Worker plus shared-buffer placements of the executor).
- Presents to a canvas (ADR 0021, ADR 0033): `WebGpuBackend` is an `IPresentingBackend`; its `ConfigureSurface` record sizes the canvas and its context (a zero size is a lost Surface, which presents nothing and is recovered by the next non-zero size) and `BindBackbuffer` makes the canvas's current texture the backbuffer handle for the Frame. The executor owns the canvas context; a Device that needs `float32-filterable` (the 3D Renderer's shadow maps) declares it with `RequireFeature`. Exercised end to end by `tests/DotNetGE.Launcher.Browser.Canvas`.
- Block-compressed textures (ADR 0040): the executor creates the BC formats and writes them in block rows, asks the adapter for `texture-compression-bc` when the Launcher declares it, and reports the features of the device it got (`IGpuExecutor.Features`), which the Backend advertises. A sampled-texture binding's `TextureSampleType` is written into the bind group layout, so a depth texture binds as `depth` or `unfilterable-float`.
- Not done: storage-texture variants beyond `rgba8unorm`, and ASTC and ETC2.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Rhi`, `DotNetGE.Rhi.CommandStream`
