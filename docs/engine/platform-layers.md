# Platform layers

A **Platform Layer** connects a Game to an operating system or a browser. [ADR 0016](../adr/0016-platform-layer-is-data-in-per-frame-and-recorded-commands-out.md) (data in per Frame, recorded commands out), [ADR 0007](../adr/0007-sdl3-on-desktop-own-browser-layer-and-own-generated-bindings.md) (SDL3 on desktop), [ADR 0006](../adr/0006-browser-v1-runs-on-mono-aot-with-the-game-hosted-in-a-worker.md) and [ADR 0021](../adr/0021-the-browser-layer-speaks-a-binary-message-protocol-and-replays-a-packed-command-stream.md) (the browser) and [ADR 0033](../adr/0033-mobile-and-console-are-designed-for-through-an-append-only-lifecycle-and-surface-contract-with-no-mobile-code-in-v1.md) (lifecycle and Surface) govern it. The Game has no loop of its own; the layer owns the clock and the loop, and this page describes what a layer must do and the three that exist.

## The contract

`IPlatformLayer` and the types around it (`FrameRequest`, `InputBatch`, `PlatformCommand`, `PlatformInfo`, `PlatformKind`, `PlatformInterface.Version`, currently 1) live in `Core`, so a Platform Layer can be written outside this repository. `samples/` holds an out-of-tree layer stub that does so.

Each loop iteration, a layer:

1. Builds a **Frame Request**: a timestamp from its own monotonic clock, the current **Surface** (size in physical pixels, display scale, orientation, physical density and a generation that changes when any of them does) and the lifecycle state.
2. Builds an **Input Batch** of everything that happened since the last Frame, in order and timestamped.
3. Calls `Game.Frame`.
4. Applies the **Platform Commands** the Game recorded during the Frame: quit, the window title, Storage reads and writes, pointer lock, and the others the layer supports. A command that needs an answer gets it back as an event in a later Frame, so the Game never blocks on the platform.

A Frame request whose timestamp goes backwards makes `Game.Frame` throw.

**Lifecycle ([ADR 0033](../adr/0033-mobile-and-console-are-designed-for-through-an-append-only-lifecycle-and-surface-contract-with-no-mobile-code-in-v1.md)).** A layer tells the Game about `Hidden`, `Suspending` and `Resumed`. Suspending is exactly one final Frame before the OS may freeze the process; the layer writes that Frame's Storage requests before returning, then withholds Frames until the Game is resumed, when the first Frame starts with a `Resumed` event. A minimised window is a Surface of zero size.

**Storage.** Two **Storage Areas**, `user` and `cache`, are blobs addressed by name. A write is atomic: a reader sees the old blob or the new one. Storage is not a save-game system and it is not a Snapshot.

**Start-up failure.** A layer presents a start-up failure (`IStartupPresenter.Present`): if no adapter meets the Requirements, the Reason Code is shown (standard error and a message box on desktop, a failure page from the Shim in the browser) or, in the headless layer, thrown as a `StartupFailedException`, instead of the Game failing in the dark.

`DotNetGE.Conformance.Platform` is the Platform Layer Conformance Suite. The desktop layer's tests run it (`tests/DotNetGE.Platform.Desktop.Tests`), and a layer written elsewhere can run it too.

```mermaid
flowchart LR
    OS["OS or browser"]
    PL["Platform Layer"]
    G["Game.Frame"]
    CMD["Recorded Platform Commands"]

    OS -- "events, clock, Surface" --> PL
    PL -- "Frame Request and Input Batch" --> G
    G --> CMD
    CMD -- "applied after the Frame" --> PL
    PL -- "window, storage, audio" --> OS
```

## Desktop (SDL3)

`DotNetGE.Platform.Desktop` (`DesktopPlatformLayer`) opens one SDL3 window, high pixel density and resizable, over generated SDL3 bindings (`DotNetGE.Bindings.Sdl3`, [ADR 0007](../adr/0007-sdl3-on-desktop-own-browser-layer-and-own-generated-bindings.md)).

```csharp
using var layer = new DesktopPlatformLayer(new DesktopOptions { Title = title, VideoDriver = driver, InitialWidth = 880, InitialHeight = 560 });
// ... make a Game, then:
layer.Attach(host.Game);
for (; frames < maxFrames && !layer.QuitRequested; frames++)
{
    layer.Step();
}
```

This is how `samples/CrateDash/CrateDash.Launcher.Windows/Program.cs` drives it. `Step()` runs one Frame, and the Launcher decides how to pace its loop (Crate Dash sleeps for what is left of 16 ms). The layer also has a `Run`, which the desktop Launcher of the sample does not use.

- **SDL3 itself** is pinned (3.4.22) and ships in per-RID native packs (`DotNetGE.Platform.Desktop.Native.win-x64` and `.linux-x64`) that an application references for the RID it targets. `Sdl3Loader` looks next to the application, in `runtimes/<rid>/native/`, then in the system search path. A missing library is a clear failure.
- **Audio.** `OpenAudioSink` opens an SDL3 audio stream on the default playback device, which `AudioBackends.ForPlatform(layer)` wraps as the Software Backend. Output is denied while the application is in the background, which the Audio Service sees as the Audio Lock.
- **Video driver.** `DesktopOptions.VideoDriver = "dummy"` runs with no display, which is how tests and the build lane check a published Launcher.
- **Storage** is plain files under `<root>/user` and `<root>/cache` (`DesktopOptions.StorageRoot`, else SDL's per-user data directory).

Not implemented: touch, pen and gamepad input events, IME composition and a text-input command, native window handles in the Surface (so rendering to the window is set up through the Backend, not read from the Surface), audio capture, and a `linux-arm64` pack. Windows is the platform checked by hand; the Linux Launcher is built from the same source for its RID but no Linux machine has run it.

## Browser

[ADR 0006](../adr/0006-browser-v1-runs-on-mono-aot-with-the-game-hosted-in-a-worker.md) and [ADR 0021](../adr/0021-the-browser-layer-speaks-a-binary-message-protocol-and-replays-a-packed-command-stream.md). `DotNetGE.Platform.Browser` runs the Game on Mono WebAssembly, ahead-of-time compiled, **single-threaded**, inside a Web Worker, with a small JavaScript Shim on the page.

```mermaid
flowchart LR
    subgraph Page["Page (main thread)"]
        Shim["Shim (DOM events, canvas, visibility, storage)"]
        Gpu["WebGPU executor"]
        Wa["WebAudio engine"]
    end
    subgraph Worker["Web Worker"]
        Host["Worker Host (handshake, boot, frame loop)"]
        Game["Game on Mono AOT"]
    end

    Shim -- "binary messages" --> Host
    Host --> Game
    Game -- "recorded commands" --> Host
    Host -- "Command Stream" --> Gpu
    Host -- "audio batches" --> Wa
    Host -- "Storage and Platform Commands" --> Shim
```

- **`BrowserPlatformLayer`** is pure managed code over the binary protocol (`BrowserProtocol` and its codecs): input posted at event time is batched into each Frame, the Game's Platform Commands go back as one message per Frame, and Storage completes asynchronously. `BrowserHost` is the only JavaScript interop (`[JSImport]` and `[JSExport]`), which is why `Platform.Browser` is in the Browser Family.
- **The Shim and Worker Host** are ES modules shipped in the `dotnetge-browser/` folder of the package: the Shim owns the canvas size and hands it to the Game as a Surface (CSS size times the device pixel ratio, following resizes), the Worker Host does a versioned handshake, boots the runtime and runs the Frame loop. Storage is IndexedDB.
- **Launcher publish.** A project with `<DotNetGEBrowserLauncher>true</DotNetGEBrowserLauncher>` on `Microsoft.NET.Sdk.WebAssembly` gets `browser-wasm`, invariant globalization, a single-threaded runtime and Mono AOT in Release (the `wasm-tools` workload needed). Publishing copies the JavaScript to `wwwroot/dotnetge-browser` and adds an `index.html` and a Boot Manifest (`dotnetge.boot-manifest.json`) that carries the Game's merged Requirements for the Worker Host to read.
- **Graphics and audio.** A Launcher that links the WebGPU Backend or the WebAudio Backend also publishes `dotnetge-webgpu/` and `dotnetge-audio/`, and the Worker Host loads their extensions so the Game in the Worker reaches the page's GPU device and `AudioContext`.
- **Networking** in the browser is the WebSocket Transport only.
- **The executor** is serial because the runtime has one thread.

The browser build is checked in headless Chromium on SwiftShader, by the `browser` lane and by the Crate Dash browser Launcher (see [Build and test](build-and-test.md)). No other browser and no real GPU adapter has been tested.

## Headless

`DotNetGE.Platform.Headless` (`HeadlessPlatformLayer`) is the reference Platform Layer and the one almost every test uses. It is purely managed and has no window:

- Its clock is virtual and advances only through `Step(TimeSpan)`, so a run depends on nothing but the steps and the scripted input.
- `ScriptInput` and its friends script keys, text, pointers, touch, gamepads and `Resize`.
- `Suspend` and `Resume` exercise the lifecycle; two in-memory Storage Areas serve Storage; `MemoryContentArea` and `DirectoryContentArea` serve the Asset Service.
- It records the Game's Platform Commands for tests to read.
- `RecordingReplayer.Replay` re-runs a Recording, compares every Platform Command and World hash and stops at the first mismatch.

A dedicated Server (`samples/CrateDash/CrateDash.Server`) is a Game stepped by this layer in real time, which is why a Game Module must not depend on a window or a Backend.

## The Launcher

A **Launcher** is the thin per-platform program that links one Platform Layer and the Backends it needs, builds the Game and starts it. It is your project, not an engine package. Its entry point differs per platform and the Game Module it runs is shared.

The responsibilities, as the Crate Dash desktop Launcher shows them, are:

1. Parse flags and construct the Platform Layer.
2. Construct a Backend, a `GraphicsService` over `DeviceFactory.Create(backend)`, and the sample's Presentation, or none when there is no adapter (the Game still runs).
3. Construct the Game (the sample does it through `CrateDashHost`) and add the Graphics Service to its Services.
4. `layer.Attach(game)`, pick the Audio Backend with `AudioBackends.ForPlatform(layer)`.
5. Step Frames until `QuitRequested`, then call `Game.Shutdown`.
6. Catch `StartupFailedException` and report it.

`DotNetGE.Launcher.Generators` merges the Requirements of every referenced assembly and emits `GeneratedRequirements` for the Launcher's start-up check and the browser's Boot Manifest (see [Rendering](rendering.md#start-up-check-and-requirements)).

**The dev launcher** (`tools/Tools.DevLauncher`, `DotNetGE.Tools.DevLauncher <module.dll>`) is a different program for development only. It loads a built Game Module into a collectible `AssemblyLoadContext` and runs it in the desktop layer. When the module file changes it waits for the build to settle and **Reloads** between two Frames: it captures a Snapshot, rewrites it for the new build's Component layouts, builds a new World and Schedule and swaps them in, all before anything of the running Game is replaced, so a failed Reload leaves the old build running ([ADR 0004](../adr/0004-hot-reload-is-whole-module-reload-with-snapshot-restore.md)). It draws the Game's World with the engine's Renderers (2D, 3D, Particles and the GUI) through the Graphics Service, and, in every configuration but Release, the Debug UI over them (F3 shows it). With `--content <folder>` it also rebakes textures, `.wgsl` shaders and Asset Sets when they change. It is the only project allowed to use `AssemblyLoadContext` (DNGE0008) and never ships. Reload handles a single World, does not re-register Input Actions, and loses state kept outside the World.
