# DotNetGE.Audio.Browser

The browser audio Backend (browser family).

- Layer: `src/` (runtime).
- ADRs: 0006, 0025, 0029, 0033 (see `docs/adr/`).
- Target: net11.0.
- Ships: `WebAudioBackend`, an `IAudioBackend` that mixes nothing itself. It turns the Audio Service's calls into the messages of `WebAudioProtocol` (add clip, remove clip, one command batch per Frame; little-endian, pinned by `tests/DotNetGE.Audio.Cases/webaudio-wire.json`, which the C# and the JavaScript Cases both read) and sends them to the engine on the page through an `IWebAudioHost`; `BrowserAudioHost` is the `[JSImport]` implementation (module `dotnetge-audio`: `open`, `send`, `drain`, `close`). Completions come back as 24-byte records the Backend drains into `Completions` at each `Submit` or `Poll`. The API is Unstable (ADR 0030).
- The engine (`js/`, packed beside the assembly under `dotnetge-audio/`): `audio-protocol.mjs` (the wire format), `audio-engine.mjs` (a Voice is an `AudioBufferSourceNode` into a `GainNode` per output channel into a `ChannelMergerNode`; the browser mixes them on its own audio thread, so a stall of the Game cannot underrun the output; a gain change is a linear ramp over one mix block) and `audio-host.mjs` (where the engine runs and how the Backend reaches it). WebAudio is DOM-only, so the engine is always on the page's main thread; with the Game in a Worker, `createWorkerBridge` and `attachEngine` carry each call as a message and each completion back, and a Game that waits for a completion must yield to its event loop, not block. `createSameThreadBridge` is the fallback placement of ADR 0006.
- The Audio Lock (ADR 0033): a browser starts an `AudioContext` suspended until a user gesture. The engine reports that as a lock-changed completion when it starts, and again when the context runs; the gesture watch (`watchGestures`) asks the context to resume on the first click, key or touch. Pause-all suspends the context and resume-all runs it again without a lock report; a context that was never allowed to run is not resumed by a pause. A locked context is never a start-up failure.
- Tests: the portable Cases in `tests/DotNetGE.Audio.Cases` (the wire format and the Backend over a fake host) on every host; the engine's own Cases under Node with a fake `AudioContext` and the Chromium Cases (the lock, a trusted gesture, output, completions, pause-all, and the output compared sample by sample with the Offline Backend's) in `tests/DotNetGE.Audio.Browser.Host.Wasm`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Audio`
