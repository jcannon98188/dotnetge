# DotNetGE.Launcher.Browser.Canvas

The browser Launcher that the `browser` lane of `eng/Build` publishes with Mono AOT and drives in headless Chromium to see a canvas frame and hear a tone (ticket 58, ADR 0006, ADR 0021, ADR 0025, ADR 0033). Its Game is the Graphics Service over the WebGPU Backend with the 2D, 3D, Particle and GUI Renderers drawing into the backbuffer (a burst of Particles simulated by the compute kernel in the browser, whose spawning step the scene retries until the Backend has made the kernel's pipeline, which it does asynchronously, because a step recorded before that is refused and the burst would never exist; and a Debug UI window drawn by the GUI Renderer's pass; the Debug UI's source is compiled in with `DOTNETGE_DEBUGUI`, because the lane publishes in Release, where the package has no types, showcase-demos/02), and the Audio Service over the WebAudio Backend looping a 440 Hz tone. The Launcher bakes its assets in memory at start (a glTF model and a sprite atlas, through the Content Build), so it carries no content folder. It declares the Requirements of the Smoke Launcher and, in addition, the `float32-filterable` Feature the 3D Renderer's shadow maps need.

What the lane checks, in both Game placements (the Web Worker and the same-thread fallback), through `main.mjs` over the DevTools protocol:

- The published Launcher boots through `dotnetge-boot.mjs` exactly as `index.html` does, and the Game draws live Frames to the page's canvas: the 3D, 2D, Particle and GUI Renderers each draw, the Debug UI's window is drawn, and the Backend hears no error from the browser (the title reads `draw=M/S/G/P/U`: 3D passes, 2D passes, GUI quads, Particle draws, Debug UI windows).
- A presented canvas frame (a screenshot of the canvas) matches `golden/canvas.png` within the tolerances named in `tolerances.json` (`canvas-channel`, `canvas-pixel-fraction`). A second Case proves the comparison bites: a frame with a block inverted, and a black frame, must fail it.
- A canvas resize is followed by the backbuffer, and a device pixel ratio change (`Emulation.setDeviceMetricsOverride`) by the backbuffer and the display scale.
- Audio plays through the Audio Service: the Audio Lock holds the output until a real click (a trusted DevTools mouse event), after which the page's audio engine reports a running context with peak and RMS above silence.
- Surface loss and restore (the canvas hidden and shown) is recovered, with the same golden frame after it, and the whole run puts no console error out.

The 3D Renderer's meshes are lit into a half-float target and tone mapped on resolve (ADR 0036), so the frame holds the tone-mapped scene and the 3D pass count of the title is two per camera. The golden was recorded on SwiftShader, the software adapter the lane runs on. To record it again after an intended change to the picture: `node tests/DotNetGE.Launcher.Browser.Canvas/main.mjs <publish>/wwwroot --update-golden`, then look at it.

- Role: the browser Launcher under test; ADR 0006, ADR 0021, ADR 0025 and ADR 0033 for what it exercises, ADR 0027 for the browser.
- Ships: no, repo-only. Not in `DotNetGE.slnx`: the lane publishes it, so a plain build never needs the `wasm-tools` workload.
- Needs the `wasm-tools` workload (`dotnet workload install wasm-tools`) and the pinned chrome-headless-shell (`build oracles fetch`). On a developer machine the lane skips loudly when either is missing; in CI it fails.
- Run by hand: `build browser`, or `dotnet publish tests/DotNetGE.Launcher.Browser.Canvas -c Release -o out` then `node tests/DotNetGE.Launcher.Browser.Canvas/main.mjs out/wwwroot [--placement same-thread]`.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Audio`, `DotNetGE.Audio.Browser`, `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.EngineShaders`, `DotNetGE.Graphics`, `DotNetGE.Gui`, `DotNetGE.Gui.Renderer`, `DotNetGE.Launcher.Generators`, `DotNetGE.Particles`, `DotNetGE.Platform.Browser`, `DotNetGE.Platform.Headless`, `DotNetGE.Renderer2D`, `DotNetGE.Renderer3D`, `DotNetGE.Rhi`, `DotNetGE.Rhi.WebGpu`
