---
kind: feature
packages: DotNetGE.Audio, DotNetGE.Core, DotNetGE.Gui, DotNetGE.Net, DotNetGE.Physics2D, DotNetGE.Platform.Browser, DotNetGE.Platform.Desktop, DotNetGE.Platform.Headless
---
Adds Crate Dash (`samples/CrateDash`), the sample game of the V1 build, which uses these packages end to end: a small 2D platformer with rigid-body physics, a GUI heads-up display, cue sounds, a Network Server and Client over UDP and WebSocket, hot reload in the Dev Launcher, and a committed Recording that replays with matching World-hash checkpoints in every Merge Gate run. It ships as a desktop Launcher (Windows and Linux, NativeAOT), a browser Launcher (Mono AOT) and a dedicated Server (NativeAOT). The game does not draw yet: the engine has no Graphics Service that puts pixels in a window.

The `crate-dash` lane of `eng/Build` publishes the three builds, runs them and archives them; the release workflow turns a `vX.Y.Z-rc.N` tag into a GitHub prerelease of the packages and these archives, after the Merge Gate and the Hardware Lane are green on that exact commit.
