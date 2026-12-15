# DotNetGE.Platform.Desktop.Native.win-x64

The pinned SDL3 binary for win-x64.

- Layer: `src/` (runtime).
- ADRs: 0007, 0030 (see `docs/adr/`).
- Target: net11.0.
- Implemented (engine-v1-build/13): the package holds no managed code, only `runtimes/win-x64/native/SDL3.dll`, the official SDL 3.4.22 release binary. It is taken from the Oracle cache (`sdl3-win-x64` in `eng/oracles/manifest.json`: the pinned URL and SHA-256, fetched by `dotnet run --project eng/Build -- oracles fetch`), so the binary a release ships is the one whose hash is committed. `eng/Sdl3Native.targets` does the packing. A dry-run pack on a machine without the cache says so and packs without the library; a publishing release (`-p:DotNetGERequireNatives=true`) fails instead. An application targeting win-x64 references this package; the desktop layer finds the library next to the application or under `runtimes/win-x64/native/`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
