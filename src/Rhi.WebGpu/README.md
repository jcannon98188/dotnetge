# DotNetGE.Rhi.WebGpu

The WebGPU Backend (browser family): a Backend whose encoders write a packed Command Stream, and the JavaScript executor that replays it on a `GPUDevice`.

- Layer: `src/` (runtime).
- ADRs: 0006, 0008, 0021 (see `docs/adr/`).
- Target: net11.0.
- `WebGpuBackend` (`[UnstableApi]`) builds one Frame stream per Device submit: the Queue segment, each submitted encoder, the readback requests (they see what the encoders did) and `EndFrame`; large writes go through an upload arena. It hands the stream to an `IGpuExecutor`: `BrowserExecutor` (three `[JSImport]` calls into the `dotnetge-webgpu` module, one per Frame) in a browser, a fake in tests.
- Completion Records (`CompletionRecords`) carry everything WebGPU answers later: pipeline readiness or failure, readback, `FrameDone`, errors and device loss. The Backend drains them at Frame start and never blocks, except in the synchronous mode the conformance host uses (`WebGpuBackendOptions.Synchronous`), where the executor can wait for the GPU.
- `js/` ships beside the assembly (package folder `dotnetge-webgpu`): `executor.mjs` (replays a Frame stream on a device), `completions.mjs` (the record writers), `command-stream.g.mjs` (generated, the decoder) and `gpu-host.mjs` (the same-thread and the Worker plus shared-buffer placements of the executor).
- Not done: presenting to a canvas (the reserved backbuffer handle), the Boot Manifest file written at build time, compressed-texture and storage-texture variants beyond `rgba8unorm`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Rhi`, `DotNetGE.Rhi.CommandStream`
