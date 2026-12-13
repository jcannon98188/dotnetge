---
kind: ticket
title: Networking architecture
status: resolved
type: grilling
blocked_by: [7, 9]
created: 2026-12-11
updated: 2026-12-11T02:51:18Z
---

## Question

What is the networking solution? Decide the topology and model (client-server, authoritative, rollback/lockstep support), the transport abstraction across native and browser, how replication integrates with ECS (generated serialisation, no reflection), the reliability/ordering channels, and what V1 ships vs defers.

## Answer

Networking is server-authoritative replication in an optional package, recorded in ADR 0005 (docs/adr/0005-networking-is-server-authoritative-replication-in-an-optional-package.md); vocabulary (Server, Client, Replication, Network Id, Connection, Transport, Channel, Message, Prediction) is in GLOSSARY.md.

Decided:
- Server-authoritative client-server (listen server included). Rollback/lockstep is deferred; V1 promises determinism only for the same build on the same platform.
- Networking is an optional package using only public core seams. Core requirements it adds: per-Component-column change stamps in the World, and scheduler support for running a named System Set over a tick range on a filtered Entity subset without advancing the Frame.
- Replication is opt-in per Component (`[Replicated]`), with generated encoders (quantisation/delta hints, no memcpy, no reflection). Replicated Entities carry a server-assigned Network Id; handles never go on the wire. One-off messages are `[NetMessage]` structs delivered as Events; no RPC-by-name.
- A Connection is bound to one World. Transports advertise capabilities; Channels are unreliable sequenced, reliable ordered, reliable unordered. Native V1 uses managed UDP with an own thin reliability layer; browser V1 uses WebSocket only, with every Channel mapped onto its reliable ordered stream. WebTransport/WebRTC is deferred.
- The Server's Fixed Update tick is the network clock; default replication every 2nd tick (30 Hz); Clients interpolate remote Entities about two send intervals behind. Joins use the replication encoder as a delta from an empty baseline, not a Snapshot.
- An in-process loopback Transport with simulated latency/jitter/loss/reordering ships in V1 (tests, headless pairs, listen server).
- V1 includes automatic Client prediction and reconciliation for value changes on existing Entities (rewind to the acknowledged tick and replay a `Predicted`-tagged prediction System Set; the generator rejects prediction-set Systems that inject Services with outside effects; Events suppressed during resimulation) and Server lag compensation via a per-tick history ring buffer. Predicted spawn/despawn (prediction keys) is deferred.
- Interest management is a per-Connection relevance filter hook only. Encryption beyond TLS WebSocket, authentication, NAT traversal and matchmaking are not designed in V1.
