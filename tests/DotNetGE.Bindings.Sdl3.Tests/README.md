# DotNetGE.Bindings.Sdl3.Tests

Tests of the binding generator (`tools/Tools.Bindgen`) and of the committed SDL3 bindings.

- Role: CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0007, ADR 0020).
- What they check: the generator on small C headers (functions, enums, structs, unions, constants, and the loud failures); the **drift check** (regenerating from the committed config and the pinned headers must reproduce every committed file, and a hand edit, a changed header or a missing file must fail); and the generated struct layouts against the C layouts the generator computed (`Generated/Sdl3Layout.g.cs` is generated too).
- The tests that load the real SDL3 are in `DotNetGE.Platform.Desktop.Tests`, which has the native library beside it.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Bindings.Sdl3`, `DotNetGE.Tools.Bindgen`, `MSTest`
