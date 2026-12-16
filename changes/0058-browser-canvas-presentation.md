---
kind: spi
packages: DotNetGE.Core, DotNetGE.Platform.Browser, DotNetGE.Rhi, DotNetGE.Rhi.CommandStream, DotNetGE.Rhi.WebGpu
---
A browser Game is now seen and heard (ADR 0006, ADR 0021, ADR 0025, ADR 0033). The Graphics Service presents its backbuffer to the page's canvas through WebGPU: the Surface gains the `Canvas` kind, the Command Stream gains the `ConfigureSurface` and `BindBackbuffer` records, `WebGpuBackend` is an `IPresentingBackend` whose executor owns the canvas context, and `BrowserPlatformLayer` names the page canvas as its Surface window. The Platform.Browser Shim owns the canvas's size: it follows a resize and a device pixel ratio change (a page moved to another screen, or zoomed) with a new Surface, and a canvas that is hidden is a Surface of zero size, which the Game does not draw to and which is recovered when the canvas is shown again (ADR 0033). The Worker Host loads worker extensions, so the published Launcher's `dotnetge-webgpu/` module runs the Backend's executor on the page canvas and the `dotnetge-audio/` module bridges the Audio Service to the page's AudioContext, which a click lifts the Audio Lock of.

A Launcher that uses the 3D Renderer's shadow maps declares `[assembly: RequireFeature(Feature.Float32Filterable)]`, so the browser Device is created with `float32-filterable`.
