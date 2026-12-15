---
kind: ticket
title: Browser message protocol and the packed RHI command stream
status: resolved
type: grilling
blocked_by: [27]
created: 2026-12-11
updated: 2026-12-13T15:53:45Z
---

## Question

Decide the wire formats of the worker-hosted browser design (ADRs 0006 and 0008), on top of the Platform Layer interface.

Questions to settle:
- The message protocol between the main-thread shim and the worker host: the message set, transferables, boot and handshake, the same-thread fallback placement running the same protocol, and the DOM-only devices that stay on the main half (audio, gamepad, fullscreen, pointer lock, IME).
- Input posted at event time from `pointerrawupdate` where available, and what other browsers do (the worker spike found per-animation-frame batching costs a whole display frame, ADR 0006).
- The packed per-Frame RHI command stream and its JS executor: opcode and handle encoding, how resources are referenced, how large buffer and texture uploads cross, error and validation reporting, and what the RHI's recording model must keep serialisable.
- Per-Frame interop stays blittable: the command stream is read from linear memory through one pointer-and-length call.
- How the protocol is tested without a real browser where possible.

## Answer

Decided with the user (grilling session, two rounds, all recommendations accepted). Vocabulary is in GLOSSARY.md (Shim, Worker Host, Command Stream, Completion Record added); the core call is ADR 0021, with ADR 0008 amended (Queue write ordering, asynchronous pipeline creation, serialisable recording model), and pointers added to ADRs 0006 and 0016.

1. **Boot and handshake:** the Shim creates a module worker and transfers the canvas; the Worker Host's JS requests the core adapter and device itself from a build-baked boot manifest, then boots .NET and replies `ready` with adapter info, features, limits, preferred canvas format and clock origin. One protocol version checked in the first message each way; every failure is one `failed{reasonCode, detail}` that the Shim turns into the ADR 0008 start-up screen (reason codes and manifest contents belong to the Requirements ticket). The same-thread placement is chosen when the worker lacks `navigator.gpu` or by a dev flag.
2. **Encoding:** hot-path messages are a bare transferable ArrayBuffer with a leading u32 channel id, in the Input Batch and Platform Command record layouts; rare control messages are structured-clone objects. A device-channel id range is reserved for audio and later devices (wire formats belong to their tickets).
3. **Input and Frame entry:** posted at event time, same-task events flushed together in fresh transferable buffers, `pointerrawupdate` where present, else flattened coalesced `pointermove` at one frame's cost; timestamps converted with the two `performance.timeOrigin` values; the worker's rAF callback fills the Input Batch region and Frame Request header and makes one payload-free `[JSExport]` `Frame()` call; resize and display scale come from the Shim as a new Surface generation.
4. **Main-half devices and commands:** keyboard, pointer, wheel, pointer lock, fullscreen, cursor, title, clipboard, IME proxy field, gamepad polling (posted on change), visibility and lifecycle live on the Shim. Platform Commands are recorded in linear memory and posted once per Frame; applied on arrival using transient activation; denials come back as the answering event and are never queued.
5. **Command Stream:** little-endian 4-byte-aligned records with a u32 header (16-bit opcode, 16-bit length in words); unknown opcode fatal; 64-bit handles cross unchanged with the low 32 bits as a table slot (generation checked in dev builds); creation and destruction are records; one attributed C# schema generates the C# encoder, a C# decoder and the JS decode skeleton, with only the WebGPU calls hand-written.
6. **Uploads:** small writes inline, large ones by offset and length into a per-Frame unmanaged upload arena reused after the frames-in-flight window; fresh linear-memory views per call; asset bytes only through the budgeted staging window, no JS-side blob path in V1.
7. **Async results and errors:** JS never calls into .NET asynchronously; Completion Records go into a completion ring in linear memory drained at Frame start (readback, `onSubmittedWorkDone` frame pacing, pipeline readiness, errors, device loss, dev shader messages). Release builds log validation errors and treat device loss as fatal; dev builds add an error scope per encoder submission.
8. **Same-thread placement:** same Worker Host module, identical messages over an in-process `MessageChannel`, canvas used directly, no direct-call shortcut.
9. **Encoders and Queue ordering:** encoders record into separate segments and Queue-level calls into one Queue segment; the Frame stream is the Queue segment then the submitted encoder segments in System order. For all Backends, Queue writes in a Frame are ordered before that Frame's submitted encoders (ADR 0008 amended).
10. **Pipelines:** creation is asynchronous at the RHI level with readiness reported later (browser uses `createRenderPipelineAsync`, other Backends are ready at creation); the asset pipeline keeps assets loading until ready; shader modules stay synchronous.
11. **Presentation:** the backbuffer is a reserved handle resolved with `getCurrentTexture()` each Frame; canvas configuration is a record issued on a Surface generation change; the preferred format comes from `ready`.
12. **Ending a run:** Quit stops the loop and the Shim dispatches a DOM event with an overridable "game ended" default; crashes and `failed` reach one overridable error screen; only the dev launcher watches for a stalled worker.
13. **JS delivery:** plain ES modules in the browser Platform Layer packages, no bundler, no runtime npm dependency, no TypeScript step in a game's build; `tsc --checkJs` with JSDoc and `@webgpu/types` in CI and dev only.
14. **Testing:** schema round-trip property tests and decoder fuzzing on CoreCLR, NativeAOT and Mono WASM; Node tests of the executor, Shim and Worker Host against fakes, compared with the C# decoder's dump; the null Backend records the same stream; the Backend and Platform Layer suites in headless Chromium in both placements; the spike's latency harness as a non-gating nightly check.

**Serialisability rules for the RHI:** no call returns something the Game must wait for, descriptors carry only handles, enums, numbers and inline UTF-8 strings, and Queue writes precede the Frame's encoders on every Backend.

**Design-for check (macOS, mobile, console):** the Command Stream is a browser Backend detail; other Backends record natively, and the amended RHI semantics (Queue write ordering, asynchronous pipeline readiness) are Backend-neutral.

**Surfaced:** fog for protocol internals and later options (see the map).
