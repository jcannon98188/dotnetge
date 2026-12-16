# Crate Dash

The sample game of the V1 build (ticket 55, ADR 0029): a small 2D platformer that uses the packages end to end. It is also the release candidate: the release pipeline (ADR 0030) builds it for every host and attaches it to the GitHub prerelease of a `vX.Y.Z-rc.N` tag.

| Project | What it is |
| --- | --- |
| `CrateDash.Game` | The portable Game: rules, physics, GUI, audio cues, networking. |
| `CrateDash.Presentation` | What draws the Game: baked art, sparks, the Presenter and the Screen a Launcher adds. |
| `CrateDash.Launcher.Windows`, `CrateDash.Launcher.Linux` | The desktop Launcher, NativeAOT, drawn live on Vulkan or Direct3D 12. |
| `CrateDash.Launcher.Browser` | The browser Launcher, Mono AOT, drawn to a canvas through WebGPU and heard through WebAudio. |
| `CrateDash.Server` | The dedicated Server, NativeAOT, UDP or WebSocket. |
| `tests/DotNetGE.CrateDash.Cases` | The Case suite (CoreCLR, NativeAOT, Mono WASM) with the Recording replay, which mixes the cues through the Offline Audio Backend. |
| `tests/DotNetGE.Images.Cases` (`CrateDashScene`) | The golden frame of the Game, its sparks and its HUD, and the Screen a Launcher uses, on Vulkan and Direct3D 12. |
| `tests/DotNetGE.CrateDash.Tests` | Records the Recording; hot-reload tests. |

Build and run:

```
dotnet run --project samples/CrateDash/CrateDash.Launcher.Windows            # a window; Linux: CrateDash.Launcher.Linux
dotnet run --project samples/CrateDash/CrateDash.Server -- --self-test
build crate-dash                                                              # publish and run everything, archive it
```

The Game is drawn and heard live (ticket 59). `CrateDash.Presentation` is what puts it on a screen: the Content Build bakes its three images into a pixel-art atlas at start, the `CrateDashPresenter` draws the World (Renderer2D sprites), the gold sparks of a collected crate (Particles) and the HUD (GUI Renderer) into whatever backbuffer a Graphics Service has, and the `CrateDashScreen` makes that one Render System of the Game. The desktop Launcher presents it to a window on Vulkan, or on Direct3D 12 with `--backend d3d12`, and plays the cues; the browser Launcher presents it to a canvas through WebGPU and plays the cues through WebAudio. Every Backend's surface is `Bgra8Unorm`, which does not encode what the engine's shaders write, so the Presenter encodes the sky, the atlas, the HUD and the sparks by hand to look like the sRGB golden.

How it is checked: `tests/DotNetGE.Images.Cases` draws the Game through the same Presenter offscreen on Vulkan and Direct3D 12 against a golden (sprites, HUD and sparks), and runs the Screen a Launcher uses over a headless layer; `tests/DotNetGE.CrateDash.Cases` replays the Recording with the cues mixed through the Offline Audio Backend; the `crate-dash` lane publishes the browser Launcher with Mono AOT and drives it in headless Chromium (a canvas screenshot, a click on the HUD, the cues heard at the page's audio output, the sparks, and the embedded Recording replayed with matching World-hash checkpoints). What CI cannot do is open a real desktop window or a real audio device: that is checked by running the Launcher by hand, which the ticket's notes record. The browser has no font to hand the HUD, so its restart button has no label there; the desktop Launcher finds a system font.
