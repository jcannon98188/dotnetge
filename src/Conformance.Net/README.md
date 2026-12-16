# DotNetGE.Conformance.Net

The Transport SPI Conformance Suite.

- Layer: `src/` (runtime).
- ADRs: 0005, 0020, 0030 (see `docs/adr/`).
- Target: net11.0. Unstable (ADR 0030), like the SPI it tests.
- What it is: a suite a Transport author runs against their own Transport. `TransportConformance.Run(args, harness factory, output)` is the entry point: the Transport supplies an `ITransportHarness` (a way to make Transports that can reach each other, fresh and unused addresses, and `Pump`, which lets time and the network move) and the suite runs its Cases through the same `CaseHost` runner as the other suites, so the report, the `--case`, `--list` and `--expect-count` flags and the NDJSON output are the same. `DotNetGE.Net.Loopback.Conformance.Host` (and its `.Wasm` twin) runs it over the loopback Transport on a lossy, jittery, reordering network; `DotNetGE.Net.Udp.Conformance.Host` and `DotNetGE.Net.WebSocket.Conformance.Host` run it over real sockets on the loopback interface (the UDP Transport drops 10% of its datagrams), their harnesses polling in real time until the network is quiet. A browser can neither listen nor use UDP, so those two have no `.Wasm` twin.
- What it checks: the Transport reporting its capabilities, connecting reported on both ends, an address nobody listens at reported as Disconnected with a reason, every client being its own Connection, a second listener at one address refused, a Disconnect reported to the other end exactly once and after the packets sent before it, a send on an ended Connection doing nothing, ReliableOrdered delivering everything once in order, ReliableUnordered delivering everything once, UnreliableSequenced never delivering an older packet after a newer one, payloads arriving unchanged and owned by the receiver, a reliable payload larger than a packet arriving whole, packets to one client not reaching another, and an unreliable packet over the packet size being refused. Cases are tagged with the capabilities they need (`--capability`), so a Transport without an unreliable channel skips the ones that do not apply.
- 15 Cases; CI expects exactly the count in `eng/case-counts.json` for each Transport (suites `Net.Conformance.Loopback`, `Net.Conformance.Udp`, `Net.Conformance.WebSocket`). The WebSocket Transport has no unreliable Channel, so one of its 15 is skipped (a skipped Case still counts).
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Net`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
