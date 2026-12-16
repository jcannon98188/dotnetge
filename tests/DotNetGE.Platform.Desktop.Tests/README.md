# DotNetGE.Platform.Desktop.Tests

Tests of the desktop Platform Layer over SDL3.

- Role: CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0007, ADR 0020).
- What they check: the SDL event to Input Batch mapping on hand-built native events (no library, no window); the file Storage Areas on a temporary directory (atomic replace, failure, file names); the library search and the Start-up Failure for a missing library; the layer driving a real SDL3 window on SDL's **dummy** video driver, with input delivered by `SDL_PushEvent` (so no display is needed); and the **Platform Layer Conformance Suite** run against the layer (`DesktopConformanceTests`).
- The audio Sink (`AudioOutputTests`): the Software Backend playing through `SdlAudioSink` on SDL's **dummy** audio driver, which consumes frames in real time with no sound card, so a CI runner needs no device; the frames the dummy device pulled are compared with the Offline Backend's mix of the same scene (oracle first, ADR 0020), the pull is checked to stop in the background and to go on after the foreground notice, and a driver SDL does not have means no Sink and a reason, never a Start-up Failure.
- The real window: `RealWindowTests` opens a visible window on the machine's own video driver, reports its Surface and takes a key through SDL's queue. It runs only when `DOTNETGE_REAL_WINDOW=1` (the Merge Gate sets it for win-x64, whose runner has a desktop session); otherwise it is skipped loudly. Pressing physical keys cannot be automated, so a key is pushed into SDL's queue, which is the path a hardware key takes from there on.
- The native library: the tests that load SDL3 need the pinned library beside the test binary (`eng/Sdl3Native.targets` copies it from the Oracle cache on win-x64, and builds `libSDL3.so.0` from the pinned source with cmake on linux-x64: `dotnet run --project eng/Build -- oracles fetch sdl3-win-x64 sdl3-source`). Missing on a developer machine they skip; under CI (ADR 0020) they fail. Only win-x64 and linux-x64 have a native pack, so on any other host they are skipped.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Audio`, `DotNetGE.Bindings.Sdl3`, `DotNetGE.Conformance.Platform`, `DotNetGE.Core`, `DotNetGE.Platform.Desktop`, `MSTest`
