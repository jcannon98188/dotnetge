# Networking is server-authoritative replication in an optional package

Networking ships as an optional package layered on the public seams of the core (Services, Systems, Events, Command Buffers). A Server, which is an ordinary headless-capable Game, owns the authoritative World; Clients mirror it and send input. A Component takes part in Replication only if its type is marked `[Replicated]`, and the source generator emits its encoder and decoder (quantisation and delta hints per field, no raw chunk copies, no reflection). Replicated Entities carry a server-assigned Network Id, because Entity handles never leave their World. Non-state messages are `[NetMessage]` unmanaged structs with generated serialisation, delivered to Systems as Events. A Connection is bound to one World, over a Transport that offers a small fixed set of Channels (unreliable sequenced, reliable ordered, reliable unordered); a Transport that is stronger than the Channel asked for simply provides more. We chose a server-authoritative model with generated, opt-in replication over peer-to-peer determinism because Windows, Linux and browser WASM cannot promise bit-exact results with each other, because the headless Game and serial-equivalent scheduler (ADRs 0001 and 0003) already make the Server a normal Game, and because opt-in marking keeps server-only and client-only state off the wire by default. Authors who expect rollback between mixed platforms, or who put non-replicated state on the wire by habit, will not find it.

## V1 ships

- Server-authoritative client-server, including a listen server (a Server whose local player is a Client over the loopback Transport).
- Native Transport: managed UDP sockets with the engine's own thin reliability layer, so no native networking library.
- Browser Transport: WebSocket only, every Channel mapped onto its single reliable ordered stream. Transports advertise capabilities (unreliable, ordered, MTU) and games may read them. A per-Connection send rate lets a WebSocket Client run slower.
- Delta Replication from per-Component change stamps, relative to each Connection's last acknowledged state. A joining or reconnecting Client receives full state through the same encoder as a delta from an empty baseline, never through a Snapshot (a Snapshot also holds non-replicated data).
- The Server's Fixed Update tick number is the network clock. By default the Server replicates every second Fixed Update (30 Hz from 60 Hz), and Clients render remote Entities from an interpolation buffer about two send intervals behind, using the Interpolation Alpha.
- An in-process loopback Transport with configurable latency, jitter, loss and reordering, for tests, headless Server and Client pairs, and listen servers.
- Client prediction and reconciliation for value changes on existing Entities. Entities tagged `Predicted` are simulated immediately on the Client by a System Set marked as the prediction set. The Client keeps a ring buffer of predicted state and sent inputs per tick; when authoritative state for tick T arrives with the acknowledged input tick, it restores every Component the prediction set writes on the predicted Entities from the ring buffer, overwrites the replicated ones with the Server's values, and re-runs the prediction set for ticks T+1 to now with the stored inputs (mechanics in ADR 0013). Everything else stays at its last received or interpolated state. The generator rejects a prediction-set System that injects a Service with outside effects (audio, rendering, input, networking) or writes a Resource, and Events sent and Command Buffers recorded during resimulation are discarded.
- Server lag compensation: a ring buffer of recent per-tick replicated state (depth a setting, a few hundred milliseconds by default), exposed as a Service so a System can ask where an Entity was at tick T.
- A per-Connection relevance filter hook for interest management.

## Deferred, and nothing in V1 precludes it

- Predicted spawn and despawn (prediction keys that match a predicted Entity to the Server's). V1 shows a cosmetic stand-in until the replicated Entity arrives.
- Unreliable browser transport: WebTransport or WebRTC data channels through JS interop (WebTransport has no .NET client, and Kestrel's server support is experimental).
- Rollback and lockstep between peers, and any bit-exact cross-platform determinism (a fixed-point or deterministic-math layer would be needed). V1 promises identical results only for the same build on the same platform.
- Spatial interest management, encryption beyond TLS WebSocket, authentication, NAT traversal and matchmaking.
- A Connection spanning more than one World, or cross-World references on the wire.

## Considered Options

- **Deterministic lockstep or rollback as the primary model**: tiny bandwidth and an exact replay, but needs bit-exact simulation across Windows, Linux and WASM, which .NET floating-point and library math do not guarantee, and constrains every author.
- **Raw chunk bytes on the wire (memcpy replication)**: trivial to write, but wastes bandwidth, leaks server-only data, and ties the wire format to padding and layout that differ between platforms.
- **Everything replicated unless excluded**: easier to start, but non-replicated state must then be opted out of, and leaks by default.
- **RPC by method name or reflection-based dispatch**: familiar from other engines, but needs reflection (ruled out by NativeAOT) and hides the set of messages from the generator.
- **A native networking library (ENet, GameNetworkingSockets, LiteNetLib's native paths)**: mature reliability and congestion handling, but a native dependency the managed-first rule excludes, and none targets the browser.
- **Defer automatic prediction from V1**: smaller scope, but selective re-execution of a System Set has to be built into the scheduler, so it is cheaper designed in now, and authors would otherwise hand-roll it.

## Consequences

- The core World records a Change Version per Component column per chunk, bumped from each System's declared write access (ADR 0003). Networking uses it for delta Replication; it is also available to other packages. See ADR 0013.
- The scheduler can run a named System Set over a range of ticks, on a filtered Entity subset, without advancing the Frame or the Game's Services. ADR 0013 describes how.
- Network identity is a Component or Tag the Server assigns; World-local Entity handles are never serialised.
- The Transport interface must support in-process, deterministic simulation from day one, since networking code is only reliably testable that way.
- Browser Clients have TCP head-of-line blocking in V1 because every Channel collapses onto one reliable ordered stream.
- The Connection handshake compares the Game's content build id (ADR 0017) and rejects a mismatch with a named reason, because Replication carries Asset Ids that only mean the same thing between identical builds. The build id excludes the Target Profile, so Windows, Linux and browser builds of one game can still play together.
- Spawning a Scene on a Server assigns Network Ids to every spawned Entity that carries a `[Replicated]` Component, at the spawn's safe point; Clients receive those Entities through Replication and never spawn the Scene themselves (a dev-time error), while cosmetic and local Scenes are spawned on each machine (ADR 0023).
- Audio is cosmetic and not replicated or rewound: `Play` calls and AudioSource starts made during a Prediction Set re-run are dropped, and authors replicate the cause and let each machine play it locally (ADR 0025).
- Determinism of the prediction set matters only for how often a Client corrects itself, not for correctness, because mismatches are overwritten by the Server's state.
