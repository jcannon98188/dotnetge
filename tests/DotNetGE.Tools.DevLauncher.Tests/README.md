# DotNetGE.Tools.DevLauncher.Tests

Tests of the dev launcher (ADR 0004): whole-module hot reload.

- Role: CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0007, ADR 0020).
- What they check: a Game Module written as C# source is compiled in the test (Roslyn plus the Component and System generators) into a real assembly on disk, hosted by `DevHost` and rebuilt in place. A same-module Reload at Frame N continues identically to an uninterrupted run (the World's Snapshot bytes match at every Frame); editing a System reloads the module and continues at the same Frame; changed Component layouts (a field added, removed or renamed, an authored `[ComponentConverter]`, a dropped Component) are migrated; a Reload that cannot happen (a file that is not a module, Systems that cannot be ordered) leaves the old build running; a replaced build is unloaded; the watcher reports a rebuilt file once it has settled.
- The desktop path: one test runs a module in the desktop Platform Layer on SDL's dummy video driver. It needs the pinned SDL3 library beside the test binary (`eng/Sdl3Native.targets`); missing on a developer machine it skips, under CI (ADR 0020) it fails.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Platform.Desktop`, `DotNetGE.Tools.DevLauncher`, `Microsoft.CodeAnalysis.CSharp`, `MSTest`
