# DotNetGE.Platform.Desktop

The desktop Platform Layer over SDL3, and its audio Sink.

- Layer: `src/` (runtime).
- ADRs: 0007, 0016, 0033 (see `docs/adr/`).
- Target: net11.0.
- Implemented (engine-v1-build/13): `DesktopPlatformLayer`, the window and its Frames. It opens one SDL3 window (high pixel density, resizable) and every Frame hands the Game the **Surface** (size in physical pixels, display scale, orientation, physical density, and a generation that changes when any of them does) and an **Input Batch** (keys with scancode, keycode, modifiers and repeat; committed text; pointer move, button and wheel in physical pixels; focus; quit requested). Platform Commands go out after the Frame: quit, window title and Storage writes and reads. `Run` loops on the calling thread (`MaxFrameRate`, 60 by default) and disposes the layer when the Game sends the quit command; `Attach` and `Step` let a host or a test drive one Frame at a time. The API is Unstable (ADR 0030).
- Lifecycle (ADR 0033): minimising is a zero-size Surface and a `Hidden` Frame, restoring brings the size back. SDL's background notice makes the next Frame the one final `Suspending` Frame (its Storage writes are on disk before `Step` returns), then no Frames run until the foreground notice, whose first Frame starts with `Resumed`; input that arrives while suspended is delivered after it. On a desktop SDL sends these notices only when the platform says so; the layer's tests send them as native events.
- Storage Areas: plain files under `<root>/user` and `<root>/cache` (root: `DesktopOptions.StorageRoot`, else SDL's per-user data directory). A write is staged in a hidden folder of the same area, flushed and renamed over the blob, so a reader or a crash sees the old blob or the new one; any failure is `Failed` and leaves the old blob whole. Names are mapped to file names that every file system accepts and that never collide, even on a case-insensitive one. The I/O is synchronous on the Game thread and finishes before the completion event is delivered in the next Frame.
- The library: `Sdl3Loader` looks for the pinned SDL3 (3.4.22) next to the application, then in `runtimes/<rid>/native/`, then the system's own search (`DesktopOptions.LibraryPath` names one exact file instead), and gives its export lookup to the generated bindings (`DotNetGE.Bindings.Sdl3`). It ships in the per-RID packs `DotNetGE.Platform.Desktop.Native.win-x64` and `.linux-x64`, which an application references for the RID it targets. A missing or wrong library is a `BootFailed` Start-up Failure.
- Start-up presenter (ADR 0022): `Present` writes the failure to standard error and shows an SDL message box.
- Not here yet: touch, pen and gamepad input, IME composition and a text-input command, native window handles in the Surface, the audio Sink, and a linux-arm64 pack.
- Tests: `tests/DotNetGE.Platform.Desktop.Tests` (the layer on SDL's dummy video driver, the Platform Layer Conformance Suite, and a real window when `DOTNETGE_REAL_WINDOW=1`).
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Bindings.Sdl3`, `DotNetGE.Core`
