# Crate Dash

The sample game of the V1 build (ticket 55, ADR 0029): a small 2D platformer that uses the packages end to end. It is also the release candidate: the release pipeline (ADR 0030) builds it for every host and attaches it to the GitHub prerelease of a `vX.Y.Z-rc.N` tag.

| Project | What it is |
| --- | --- |
| `CrateDash.Game` | The portable Game: rules, physics, GUI, audio cues, networking. |
| `CrateDash.Launcher.Windows`, `CrateDash.Launcher.Linux` | The desktop Launcher, NativeAOT. |
| `CrateDash.Launcher.Browser` | The browser Launcher, Mono AOT. |
| `CrateDash.Server` | The dedicated Server, NativeAOT, UDP or WebSocket. |
| `tests/DotNetGE.CrateDash.Cases` | The Case suite (CoreCLR, NativeAOT, Mono WASM) with the Recording replay. |
| `tests/DotNetGE.CrateDash.Tests` | Records the Recording; hot-reload tests. |

Build and run:

```
dotnet run --project samples/CrateDash/CrateDash.Launcher.Windows            # a window; Linux: CrateDash.Launcher.Linux
dotnet run --project samples/CrateDash/CrateDash.Server -- --self-test
build crate-dash                                                              # publish and run everything, archive it
```

The Game does not draw yet: the engine has no Graphics Service to put pixels in a window, so the sample is logic, physics, GUI layout, audio cues, networking, hot reload and Recordings. See `CrateDash.Game`'s README.
