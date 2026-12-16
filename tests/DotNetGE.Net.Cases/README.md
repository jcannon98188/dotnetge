# DotNetGE.Net.Cases

The portable replication suite: a Server and Clients over the loopback Transport, tested through the public API only.

- Role: ADR 0005's Replication and ADR 0020's testing model. A `Rig` runs a Server Game and any number of Client Games, each on its own headless layer and virtual clock, joined by a `LoopbackNetwork`; it steps the network and every Game one Frame at a time, so a Case is exact and repeatable. Runs on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Net.Cases.Host` and `.Host.Wasm`).
- Covers: the full-state join and the deltas after it (spawn, edit, add and remove a Component, despawn, Entity references, text by value, a state too large for a packet), the handshake and its named refusals (content build id, replication schema), relevance filtering and a per-Client send interval, `[NetMessage]`s in both directions with Entity fields mapped, the convergence property under random churn over a lossy, reordering network (many fixed seeds and one per run), and a Recording that suspends longer than the timeout, after which the Client rejoins by full state and sets its tick clock again.
- The Transport Conformance Suite itself is `DotNetGE.Conformance.Net`; the loopback Transport runs it in `DotNetGE.Net.Loopback.Conformance.Host`.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Net`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Net`, `DotNetGE.Platform.Headless`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
