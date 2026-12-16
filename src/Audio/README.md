# DotNetGE.Audio

The Audio Service, mixer and the Audio Backend SPI.

- Layer: `src/` (runtime).
- ADRs: 0025, 0033 (see `docs/adr/`).
- Target: net11.0.
- Ships: the Audio Service (`AudioService`: Voices, Buses, spatial panning for mono, stereo, 5.1 and 7.1, optional Doppler, Voice stealing, pause-all in the final `Suspending` Frame, the Audio Lock), the Audio Source and Audio Listener Components, the Mixer asset (`Mixer`, `MixerBus`, baked `audio-mixer`), the Audio Clip asset (`AudioClip`, baked `audio-clip`, a managed WAV decoder), the Audio Backend SPI (`IAudioBackend` with one blittable `AudioCommand` batch per Frame and a lock-free completion queue) and the `NullAudioBackend`, `OfflineAudioBackend` and `SoftwareAudioBackend`, which share one managed mix engine (float at 48 kHz in 256-frame blocks over at most 8 channels). The Software Backend mixes in the callback of a platform `IAudioSink` (the desktop Platform Layer's is SDL3 audio): the callback is allocation-free and lock-free, takes its commands through a single-producer ring, and holds the output denied (the Audio Lock) while the application is in the background. The browser Backend is `DotNetGE.Audio.Browser`.
- Not yet here: compressed clips (FLAC, Vorbis) and streaming.
- Core has no Transform Component, ECS Events or Service injection into Systems yet, so Audio Sources and the Audio Listener carry their own positions, the Game calls `AudioService.Update` once per Frame, and the service lists its events in `AudioService.Events`.
- Tests: `tests/DotNetGE.Audio.Cases`. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`
