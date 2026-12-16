# DotNetGE.Audio.Browser.Host.Wasm

The Mono WASM host that runs the WebAudio Backend's Cases in headless Chromium (acceptance of the Audio output Backends ticket). The Cases run inside the Mono runtime in a Web Worker with a `WebAudioBackend` over `BrowserAudioHost`; the engine and the real `AudioContext` live on the page's main thread (`src/Audio.Browser/js`), joined by a message port (messages out, completion records back). A Case that waits for an answer yields to the Worker's event loop, so the Cases are async and `Program.cs` is a small runner of its own that prints the same NDJSON as the shared one (`--expect-count`, `--case`, `--list`).

`main.mjs` serves the published app, the engine's JavaScript and this directory on a loopback port, opens `index.html` in chrome-headless-shell (the pinned Oracle of ADR 0027, fetched by `build oracles`; `DOTNETGE_CHROME` overrides it, and outside CI an installed Edge or Chrome is used as a last resort) with `--autoplay-policy=document-user-activation-required`, and relays the NDJSON the page posts. A user gesture cannot be faked from script, because a browser counts only real input: when a Case asks for one, `main.mjs` sends a click over the DevTools protocol, which the browser treats as the user's. The browser's own errors (a node that would not connect, a clip it could not decode) are not completions, so `Program.cs` prints the page's list of them after the run and fails if there were any.

Two suites run through it (`eng/case-counts.json`, WASM only):

- `Audio.Browser`: the Chromium Cases in `ChromiumCases.cs`. The Audio Lock is reported before a gesture while the context stays suspended and silent; after a trusted click the lock lifts and sound reaches the output; a one-shot Voice reports `VoiceFinished` and a stopped one reports nothing; pause-all suspends the context without a lock and resume-all runs it again; and five scenes (a sine sweep with panned gains, impulses of a clip at half the mix rate, looped noise that starts late, a sine at a pitch of 1.3, a stereo clip) are rendered on an `OfflineAudioContext` by the same engine and compared sample by sample with the Offline Backend's mix, within the named tolerance `webaudio-sample` (`tolerances.json`). The Cases share one page and so one user activation, which a browser never takes back: the lock Case runs first.
- `Audio.Browser.Engine`: the JavaScript half's own Cases in `engine-cases.mjs` (`--engine`), which run under Node against the fake `AudioContext` of `fake-audio.mjs`: the wire format against `tests/DotNetGE.Audio.Cases/webaudio-wire.json`, the lock reporting, routing, timing and completions of the engine, the gesture watch, and both bridges.

Headless Chromium has no sound card, so what the Cases show is the browser's graph and clock running and the output a tap on the destination sees, not sound from a speaker.

- Role: the Mono WASM host of ADR 0006, ADR 0020 and ADR 0027 for the WebAudio Backend.
- Ships: no, repo-only. Not in `DotNetGE.slnx`: the `cases` lane of `eng/Build` publishes it, so a plain build never needs the browser-wasm runtime pack.
- Run by hand: `dotnet publish tests/DotNetGE.Audio.Browser.Host.Wasm -c Release -o out`, then `node tests/DotNetGE.Audio.Browser.Host.Wasm/main.mjs out/wwwroot [--case NAME] [--list]`, or `node tests/DotNetGE.Audio.Browser.Host.Wasm/main.mjs out/wwwroot --engine` for the JavaScript Cases.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Audio`, `DotNetGE.Audio.Browser`
