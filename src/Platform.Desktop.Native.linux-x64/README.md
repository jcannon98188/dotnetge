# DotNetGE.Platform.Desktop.Native.linux-x64

The pinned SDL3 binary for linux-x64.

- Layer: `src/` (runtime).
- ADRs: 0007, 0030 (see `docs/adr/`).
- Target: net11.0.
- Implemented (engine-v1-build/13): the package holds no managed code, only `runtimes/linux-x64/native/libSDL3.so.0`. SDL publishes no Linux binaries, so `eng/Sdl3Native.targets` builds the library with cmake from the pinned, hash-checked source tarball (`sdl3-source` in `eng/oracles/manifest.json`, SDL 3.4.22) the first time a Linux x64 machine needs it, and reuses the build from the Oracle cache. The build needs a C toolchain, cmake and the usual SDL development packages (X11, Wayland, ALSA, PulseAudio, udev, DBus, Mesa headers: see the Merge Gate and release workflows). A dry-run pack on a machine that cannot build it says so and packs without the library; a publishing release (`-p:DotNetGERequireNatives=true`) fails instead. An application targeting linux-x64 references this package; the desktop layer finds the library next to the application or under `runtimes/linux-x64/native/`.
- Unverified when written: the cmake build and the library were written on Windows, with no Linux machine to run them on, so the first Linux run of the Merge Gate is their first proof.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
