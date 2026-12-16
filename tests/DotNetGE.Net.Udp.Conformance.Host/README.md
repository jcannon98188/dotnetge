# DotNetGE.Net.Udp.Conformance.Host

A thin executable that runs the Transport Conformance Suite against the UDP Transport through `TransportConformance.Run`: `dotnet run` on CoreCLR, and published with NativeAOT by the `cases` lane of `eng/Build`. The Transports talk over real sockets on the loopback interface and the Transport itself drops a tenth of the datagrams it sends (a fixed seed), so the suite proves the Channel guarantees hold on top of a lossy datagram network.

- Role: the CoreCLR and NativeAOT hosts of the UDP Transport's conformance run (ADR 0005, ADR 0020, ADR 0027). There is no Mono WASM twin: a browser has no UDP.
- The harness polls the Transports in real time (`UdpTransport.Poll`) and treats the network as settled once none of them has work in progress for a moment.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Net`, `DotNetGE.Net`
