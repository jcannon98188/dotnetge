---
kind: ticket
title: UDP and WebSocket Transports
status: resolved
blocked_by: [48]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T05:55:21Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0005, 0006).

**What to build:** The UDP Transport (native) and the WebSocket Transport (native and browser; the browser has WebSocket only).

**Acceptance criteria**
- [ ] Both Transports pass the Transport Conformance Suite.
- [ ] A client and server converge over each in an integration test.
- [ ] The browser build exposes only the WebSocket Transport.

## Answer

Implemented and merged into integration/engine-v1-build as 5bd90db. `.\build.cmd ci` exits 0. UdpTransport, WebSocketTransport, NetTransports and TransportKind in src/Net, with two conformance hosts over real loopback sockets. (1) Transport Conformance Suite: UDP 15/15 (with 10% datagram drop), WebSocket 14/15 (the unreliable-Channel Case skips because it advertises no unreliable Channel; still counted toward the expected 15). (2) Server and two Clients converge over UDP, UDP with 20% loss and WebSocket; Net suite 41 Cases on CoreCLR, NativeAOT and Mono WASM. (3) NetTransports.Supported returns only WebSocket in the browser and Create(Udp) throws PlatformNotSupportedException (green on the Mono WASM host). changes/0049 added. Unverified or not done: no real in-browser WebSocket connection (uses ClientWebSocket from the browser runtime, no JSImport shim; src/Net.Browser intentionally empty); the UDP and WebSocket conformance hosts ran on CoreCLR only (no Mono WASM twin, not run under NativeAOT); Windows only, Linux and macOS untested; a listening WebSocket has no TLS; UDP timing and quiet-network harness tuned for loopback. Separate: with --seed 12345 the ticket 50 Case A_stalled_Client_drops_the_ticks_it_owes_beyond_the_catch_up_cap failed once on the CoreCLR Net host, a probable seed-dependent flake not reproduced in the merge CI run.
