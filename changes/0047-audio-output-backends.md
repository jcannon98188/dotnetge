---
kind: spi
packages: DotNetGE.Audio, DotNetGE.Audio.Browser, DotNetGE.Core, DotNetGE.Platform.Desktop, DotNetGE.Bindings.Sdl3
---
Adds the two Audio output Backends. `SoftwareAudioBackend` mixes on the platform's audio thread with the same managed mixer as the Offline Backend and plays through an `IAudioSink` (new in `DotNetGE.Core`, Unstable), which the desktop Platform Layer supplies over SDL3 audio (`DesktopOptions.AudioDriver` picks the driver, so a CI runner can use SDL's dummy one); the mixer callback is `[UnmanagedCallersOnly]` and takes no lock and makes no allocation. `DotNetGE.Audio.Browser` adds `WebAudioBackend`, which drives WebAudio nodes from the main-thread Shim through `IWebAudioHost` (`BrowserAudioHost` is the `[JSImport]` implementation), reports the Audio Lock while the browser keeps the `AudioContext` suspended until a user gesture, and ships the engine as `js/audio-engine.mjs`. `DotNetGE.Bindings.Sdl3` gains the SDL audio functions.
