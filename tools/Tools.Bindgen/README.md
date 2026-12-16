# DotNetGE.Tools.Bindgen

Generates the committed SDL3 bindings (and, with their tickets, the Vulkan and D3D12 ones) from pinned C headers.

- Layer: `tools/` (build-time only).
- ADRs: 0007, 0029 (see `docs/adr/`).
- Target: net11.0.
- Adding a project edge means editing `eng/dependencies.json` and the line below in the same change.

## Use

```
dotnet run --project tools/Tools.Bindgen -- sdl3            # regenerate and write the files that changed
dotnet run --project tools/Tools.Bindgen -- sdl3 --check    # write nothing; exit 1 if a committed file is out of date (the drift gate)
```

- Input: `sdl3.bindgen.json` (every function, type and constant is listed by name) and the pinned SDL3 headers under `headers/sdl3/` (with SDL's zlib licence). A new SDL3 release changes nothing until both are updated together.
- Output: `src/Bindings.Sdl3/Generated/Sdl3.{Types,Constants,Functions}.g.cs`, and the layout test table `tests/DotNetGE.Bindings.Sdl3.Tests/Generated/Sdl3Layout.g.cs`. Regenerating with no input change writes no diff; `DotNetGE.Bindings.Sdl3.Tests` runs the check, so `dotnet test` (and CI) fails on drift.
- After regenerating, the public API of the bindings changes: the build reports each new line as DNGE0301, to be added to `src/Bindings.Sdl3/PublicAPI.Unshipped.txt`.
- The generator reads the headers itself (a small C preprocessor-lite, a declaration parser and a constant-expression evaluator), so it needs no libclang and no native tool. A declaration it cannot read is an error that names it, never a silent gap.
- Generated code is blittable structs laid out as C lays them out (x64), `delegate* unmanaged` calls, and a `Load` that resolves every export through a lookup the caller supplies: the bindings never load a library.

Allowed references: none
