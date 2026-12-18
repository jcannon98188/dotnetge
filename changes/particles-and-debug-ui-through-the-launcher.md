---
kind: fix
packages: DotNetGE.Particles, DotNetGE.DebugUi
---
A Game run by the dev launcher now draws its Particles and, in every configuration but Release, the Debug UI. The launcher adds the `EmitterRegistry` to the Game's Services, makes the Particle Renderer from the engine's built-in shaders and adds its Systems, registers the loaders of baked sprite atlases and sprites, and adds a `DebugUiService` (shown by F3) as a command source of the GUI Renderer, so its windows are drawn over everything else. The Particle image Cases now run through the Graphics Service like a Game's Render Systems, and the browser Canvas Launcher draws a burst of Particles and a Debug UI window, which its golden frame holds. No public API changes.
