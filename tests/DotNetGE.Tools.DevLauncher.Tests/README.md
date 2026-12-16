# DotNetGE.Tools.DevLauncher.Tests

Tests of the dev launcher (ADR 0004): whole-module hot reload.

- Role: CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0007, ADR 0020).
- What they check: a Game Module written as C# source is compiled in the test (Roslyn plus the Component and System generators) into a real assembly on disk, hosted by `DevHost` and rebuilt in place. A same-module Reload at Frame N continues identically to an uninterrupted run (the World's Snapshot bytes match at every Frame); editing a System reloads the module and continues at the same Frame; changed Component layouts (a field added, removed or renamed, an authored `[ComponentConverter]`, a dropped Component) are migrated; a Reload that cannot happen (a file that is not a module, Systems that cannot be ordered) leaves the old build running; a replaced build is unloaded; the watcher reports a rebuilt file once it has settled.
- Asset and Shader reload (engine-v1-build/52, `ContentReloadTests`): a folder of sources (PNG files made in memory, small WGSL Shaders) is baked into a Game's Content Area by `ContentReloader`. Changing a texture or a Shader source gives the Game new data behind the same `AssetRef<T>`, a Shader that does not compile is reported with file, line and code and the previous Shader stays the instance behind the reference while the rest of the folder reloads, a texture that is not a PNG is reported and kept, a changed `#import` reloads the Shaders that use it, content that cannot be built the first time is refused, and the folder watcher reports a save once.
- The desktop path: one test runs a module in the desktop Platform Layer on SDL's dummy video driver. It needs the pinned SDL3 library beside the test binary (`eng/Sdl3Native.targets`); missing on a developer machine it skips, under CI (ADR 0020) it fails.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Graphics`, `DotNetGE.Platform.Desktop`, `DotNetGE.Tools.DevLauncher`, `Microsoft.CodeAnalysis.CSharp`, `MSTest`
