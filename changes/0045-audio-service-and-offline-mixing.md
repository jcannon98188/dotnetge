---
kind: spi
packages: DotNetGE.Audio
---
Adds the Audio Service and offline mixing: `AudioService` plays Voices through an `IAudioBackend`, with Audio Source and Audio Listener Components, the `Mixer` asset with Buses, gain, mute and ducking, a managed WAV decoder and baked `AudioClip` assets, spatial panning and distance attenuation, optional Doppler, Voice stealing by priority, pause-all in the final `Suspending` Frame and the Audio Lock with `AudioLockChanged`. `NullAudioBackend` and `OfflineAudioBackend` are the first Backends; the offline one renders a deterministic mix on demand.
