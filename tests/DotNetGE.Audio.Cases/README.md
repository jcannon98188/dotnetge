# DotNetGE.Audio.Cases

The Audio suite: the Audio Service, the Mixer asset, WAV decoding, the Null and Offline Backends and the pause-all and Audio Lock behaviour, tested through the public API only.

- Role: ADR 0025's platform-independent audio core. Sounds are played through `AudioService` onto an `OfflineAudioBackend` (renders on demand) or a `NullAudioBackend` (virtual clock, audio discarded), and the rendered samples are compared with a reference mix worked out in the Case from the clip, the gain and the pan law. Runs on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Audio.Cases.Host` and `.Host.Wasm`).
- Tolerances live in `tolerances.json`, each with its recorded reason, and are embedded so every host reads the same values.
- Covers: `WavCases` (the managed WAV decoder, baked clips), `MixerCases` (the Bus tree, baking, gain, mute and ducking), `MixCases` (the offline mix: resampling, looping, gain ramps, chunk independence, 16-bit output, layouts), `ServiceCases` (spatial panning and attenuation for stereo, 5.1 and 7.1, Doppler, Voice handles, stealing, command batches, the Null Backend), `LockCases` (`AudioLockChanged`, the held-sound policy), `PauseCases` (pause-all in the final `Suspending` Frame, resume, no replay, through the headless Platform Layer too) and `SourceCases` (Audio Sources and the Audio Listener in a World, with clips and Mixers baked and loaded by the Asset Service), `SoftwareBackendCases` (the Software Backend's mix against the Offline Backend's, with no device) and `WebAudioCases` (the WebAudio Backend's wire format against `webaudio-wire.json`, hand-worked bytes the JavaScript Cases read too, and the Backend over a fake host; the engine itself is tested in `tests/DotNetGE.Audio.Browser.Host.Wasm`).
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Audio`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Audio`, `DotNetGE.Audio.Browser`, `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.Platform.Headless`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
