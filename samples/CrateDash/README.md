# Crate Dash

The sample game of the V1 build (ticket 55, ADR 0029): a small 2D platformer that uses the packages end to end. It is also the release candidate: the release pipeline (ADR 0030) builds it for every host and attaches it to the GitHub prerelease of a `vX.Y.Z-rc.N` tag.

| Project | What it is |
| --- | --- |
| `CrateDash.Game` | The portable Game: rules, physics, GUI, audio cues, networking. |
| `CrateDash.Launcher.Windows`, `CrateDash.Launcher.Linux` | The desktop Launcher, NativeAOT. |
| `CrateDash.Launcher.Browser` | The browser Launcher, Mono AOT. |
| `CrateDash.Server` | The dedicated Server, NativeAOT, UDP or WebSocket. |
| `tests/DotNetGE.CrateDash.Cases` | The Case suite (CoreCLR, NativeAOT, Mono WASM) with the Recording replay, which mixes the cues through the Offline Audio Backend. |
| `tests/DotNetGE.Images.Cases` (`CrateDashScene`) | The golden frame of the Game and its HUD, drawn offline on the Vulkan Backend. |
| `tests/DotNetGE.CrateDash.Tests` | Records the Recording; hot-reload tests. |

Build and run:

```
dotnet run --project samples/CrateDash/CrateDash.Launcher.Windows            # a window; Linux: CrateDash.Launcher.Linux
dotnet run --project samples/CrateDash/CrateDash.Server -- --self-test
build crate-dash                                                              # publish and run everything, archive it
```

The Game is drawn and heard offline, through the same renderers a window would use: `tests/DotNetGE.Images.Cases` draws it (the Renderer2D sprites of the Hero, crates and walls, and the HUD through the GUI Renderer with Lato text) on the Vulkan Backend against a golden, and `tests/DotNetGE.CrateDash.Cases` replays its Recording with the cues mixed through the Offline Audio Backend. As built, two things are not there, for named reasons. The picture is not put in a window or a browser canvas, because that is the Graphics Service's job (it owns the Device, the presentation target and swapchain recreation, ADR 0008, ADR 0010, ADR 0022) and `src/Graphics` holds only its start-up check; and the engine's shaders are not precompiled for a published Launcher yet (ADR 0009: the Shader Compiler is dev tooling), so a Launcher has no SPIR-V or DXIL to hand a Device. The browser Launcher is silent, because `Platform.Browser`'s worker host registers only the `dotnetge-host` module imports and has no hook for the `dotnetge-audio` module and the page-side engine that `WebAudioBackend` needs (that backend passes its own Chromium Cases in `tests/DotNetGE.Audio.Browser.Host.Wasm`); the desktop Launchers do play the cues.
