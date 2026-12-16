# DotNetGE.Net.WebSocket.Conformance.Host

A thin executable that runs the Transport Conformance Suite against the WebSocket Transport through `TransportConformance.Run`: `dotnet run` on CoreCLR, and published with NativeAOT by the `cases` lane of `eng/Build`. The Transports talk over real TCP sockets on the loopback interface, a listening one answering the HTTP upgrade itself, so the suite proves the Channel guarantees hold on the one reliable ordered stream a WebSocket gives. The unreliable-Channel Case skips itself: the WebSocket Transport advertises no unreliable Channel.

- Role: the CoreCLR and NativeAOT hosts of the WebSocket Transport's conformance run (ADR 0005, ADR 0020, ADR 0027). There is no Mono WASM twin: a browser cannot listen for a client.
- The harness waits in real time until no Transport has had any activity for a moment (`WebSocketTransport.Poll`).
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Net`, `DotNetGE.Net`
