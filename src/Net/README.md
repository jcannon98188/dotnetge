# DotNetGE.Net

Server-authoritative replication and the Transport SPI.

- Layer: `src/` (runtime).
- ADRs: 0005 (see `docs/adr/`).
- Target: net11.0. Everything here is Unstable (ADR 0030) until a second Transport and a shipped game have exercised it.
- The Transport SPI: `ITransport` (`Listen`, `Connect`, `Send` on a `Channel`, `Disconnect`, a polled `TryReceive` of `TransportEvent`s) with three channels, UnreliableSequenced, ReliableOrdered and ReliableUnordered, and `TransportCapabilities` (the largest datagram, which channels exist). A Transport is a packet pipe: it knows nothing of Entities. `DotNetGE.Conformance.Net` is the suite every Transport must pass.
- `LoopbackNetwork` and `LoopbackTransport`: an in-process Transport over virtual time that can lose, delay, jitter and reorder unreliable packets (`LoopbackOptions`, a seeded generator so a run is repeatable) and keeps the reliable channels reliable by retransmission. It is the Transport the Cases and the Conformance Suite use, and a Game can use it for a local-host session.
- `NetworkServer` and `NetworkClient`: the endpoints. `Attach` them to a Game (they bring two exclusive Systems for the Server and one for the Client, in `Systems`, to register with it) and they run in the Game's Phases: the Server receives in Input and sends in Update. A Client joins with a handshake that carries a magic number, the protocol version, a content build id and a hash of the replicated schema, and is refused by a named reason when any differs. The first state a Client gets is the full state; after that the Server sends deltas against the last state the Client acknowledged, so a lost packet costs nothing but time and no packet needs to be resent. A state too large for a packet goes by the reliable channel, one in flight. The Client keeps what it has been told across a rejoin, so a reconnect after a timeout or a suspension ends with the same Entities, not new ones.
- `[Replicated]` Components (in Core) are the replicated state: a Server gives an Entity with one a `NetworkId` (`NetworkIdAllocator`, which never reuses an id), the Client creates and destroys its own Entities to match, and an `Entity` field travels as a Network Id and arrives as the receiver's own Entity. A text field travels by value. `NetworkServer.RelevanceFilter` decides what each Client sees and `SetSendInterval` how often it hears.
- `[NetMessage]` structs (the attribute is here, the generator in `DotNetGE.Core.Generators`) are plain data sent either way with `Send` and `Broadcast` on any channel and received with `TakeMessages<T>`, which drains an inbox; an Entity field is mapped like a replicated one.
- Time: a state carries the Server's Fixed Update tick, and the Client keeps an estimate of it (`EstimatedServerTick`), set again outright after a gap and smoothed otherwise. A Client that runs no Frame for longer than `NetworkClientOptions.Timeout` (a suspended application, ADR 0033) drops its Connection and rejoins by full state.
- Not here yet: prediction, interpolation and lag compensation (ADR 0005's later layers), quantised or compressed fields, and a real network Transport.
- `DotNetGE.Core` shows its internals to this assembly (`InternalsVisibleTo`): replication reads and writes Component values by their descriptors straight in the chunks, which the public World API does not expose.
- Tested by `tests/DotNetGE.Net.Cases` (the replication suite) and, for the loopback Transport, the Conformance Suite in `tests/DotNetGE.Net.Loopback.Conformance.Host`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`
