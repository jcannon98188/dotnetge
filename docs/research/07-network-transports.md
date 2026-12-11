# Research 07: Network transports from .NET native and browser

Ticket: `engine-architecture/07`. Researched 2026-12-10. Facts and constraints only; no engine design decisions are made here.

Question: which network transports can one game networking layer use across Windows, Linux and browser WASM from .NET 11? Covers WebSocket, WebRTC data channels, WebTransport, raw UDP and System.Net.Quic, including what is reachable from .NET in the browser, reliability and ordering options, NAT traversal, and server-side hosting implications.

Version baseline: .NET 11 is GA as of this research (the .NET 11 "what's new" pages say "last updated for the general availability (GA) release"). `dotnet/runtime` `main` is now .NET 12 alpha (`eng/Versions.props` MajorVersion 12). Where code was inspected it was checked on both `main` and `release/11.0`.

## 1. Summary matrix

| Transport | Windows/Linux native .NET 11 | Browser WASM .NET 11 | Reliability / ordering | Browser support (Dec 2026) |
|---|---|---|---|---|
| WebSocket | Yes, built in (client and Kestrel server) | Yes, `ClientWebSocket` wraps the JS `WebSocket` | Reliable, ordered only (TCP) | All major browsers |
| WebRTC data channel | No first-party .NET API; third-party only | No .NET API; JS interop to browser `RTCPeerConnection` | Per channel: reliable or unreliable, ordered or unordered | Chrome 24, Firefox 22, Safari 11 |
| WebTransport | Server: Kestrel, experimental, no datagrams. Client: no .NET API | No .NET API; JS interop to browser `WebTransport` | Streams (reliable, ordered per stream) plus datagrams (unreliable, unordered) | Chrome 97, Firefox 114, Safari 26.4; W3C Candidate Recommendation |
| Raw UDP | Yes (`Socket`, `UdpClient`) | No: `System.Net.Sockets` is a platform-not-supported stub | Unreliable, unordered (you build the rest) | Not available to web content |
| System.Net.Quic | Yes (Windows 11 / Server 2022+, Linux with `libmsquic`); stable since .NET 9; no datagram API | No: platform-not-supported stub | QUIC streams only (reliable, ordered per stream); QUIC datagrams not exposed | Not applicable |

## 2. WebSocket

### .NET native
- `ClientWebSocket` and the ASP.NET Core WebSockets middleware are built in. Server hosting is any OS supported by ASP.NET Core; IIS needs the WebSocket Protocol feature enabled. Source: [WebSockets support in ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/websockets?view=aspnetcore-11.0) (page updated 2026-12-03).
- WebSockets over HTTP/2 (RFC 8441) is supported in Kestrel since .NET 7, with automatic version negotiation. Chrome, Edge and Firefox 128+ enable it by default. IIS supports WebSockets but not over HTTP/2. Same source.
- Server defaults: `KeepAliveInterval` 2 minutes, `KeepAliveTimeout` infinite (disabled), all origins allowed unless `AllowedOrigins` is set. The server is not told about a lost client unless a timeout is configured. Same source.
- Compression (permessage-deflate) is opt-in on the server via `DangerousEnableCompression`; the docs warn of CRIME/BREACH exposure and note the browser API cannot disable compression per send. Same source.
- `ClientWebSocket` supports exactly one outstanding send and one outstanding receive at a time per object. Source: [ClientWebSocket class](https://learn.microsoft.com/en-us/dotnet/api/system.net.websockets.clientwebsocket?view=net-11.0) (page updated 2026-05-27).

### Browser WASM
- `System.Net.WebSockets.Client` has a `net11.0-browser` target. The browser implementation is `BrowserWebSocket`, built on `System.Runtime.InteropServices.JavaScript` (`JSObject`), so it drives the browser's own `WebSocket`. Sources: `dotnet/runtime` `src/libraries/System.Net.WebSockets.Client/src/System.Net.WebSockets.Client.csproj` and `.../BrowserWebSockets/BrowserWebSocket.cs` (checked on `main` and `release/11.0`).
- Many `ClientWebSocketOptions` members are marked `[UnsupportedOSPlatform("browser")]`: `SetRequestHeader`, `Credentials`, `UseDefaultCredentials`, `Proxy`, `ClientCertificates`, `RemoteCertificateValidationCallback`, `Cookies`, `KeepAliveInterval`, `KeepAliveTimeout`, `DangerousDeflateOptions`, `SetBuffer`, `CollectHttpResponseDetails`, `HttpVersion`, `HttpVersionPolicy`. Source: `ClientWebSocketOptions.cs` in the same folder.
- Browser `WebSocket`: Chrome 5, Firefox 11, Safari 5. The `WebSocketStream` API (backpressure) is non-standard-track and experimental: Chrome 124 only, Firefox and Safari false. Source: [MDN browser-compat-data](https://github.com/mdn/browser-compat-data), `api/WebSocket.json` and `api/WebSocketStream.json`, commit `6176be2` (2026-12-10).

### Reliability and ordering
- WebSocket (RFC 6455) runs over TCP: reliable and ordered, no unreliable mode. Head-of-line blocking is inherent. The ASP.NET Core docs describe it as "two-way persistent communication channels over TCP connections".

## 3. WebRTC data channels

### Protocol facts
- Stack: SCTP over DTLS over ICE over UDP; this "provides a NAT traversal solution together with confidentiality". Source: [RFC 8831](https://www.rfc-editor.org/rfc/rfc8831.html) section 1.
- Each channel is configured as reliable or unreliable and ordered or unordered. Partial reliability uses timed (RFC 3758) or limited-retransmission (RFC 7496) policies. RFC 8831 section 6.1: limiting retransmissions to zero with unordered delivery "provides a UDP-like service where each user message is sent exactly once".
- W3C `RTCDataChannelInit` (Recommendation 2025-03-13): `ordered` (default `true`), `maxPacketLifeTime` (ms), `maxRetransmits`, `protocol`, `negotiated`, `id`. Source: [WebRTC 1.0 REC](https://www.w3.org/TR/2025/REC-webrtc-20250313/) section 6.2. Values "may be clamped" by the user agent.
- Message size: `RTCSctpTransport` max message size is taken from the SDP `max-message-size` attribute (RFC 8841) or defaults to 65536 if absent. RFC 8831 section 6.6: without message interleaving (RFC 8260) senders SHOULD limit messages to 16 KB.
- Congestion control is per SCTP association, so all channels on one peer connection share one congestion window (RFC 8831 section 5).
- `RTCDataChannel` is transferable per the W3C spec (section 6.2.6 "Transfering data channel"); see the spec for worker details. Not independently verified in browsers.
- Browser support (BCD): `RTCPeerConnection` Chrome 56, Firefox 44, Safari 11; `RTCDataChannel` Chrome 24, Firefox 22, Safari 11; `maxRetransmits` Chrome 30 / Firefox 62 / Safari 11; `maxPacketLifeTime` Chrome 56 / Firefox 62 / Safari 11. Source: MDN BCD as above.

### .NET availability
- No WebRTC API exists in the .NET BCL or ASP.NET Core (none found in Microsoft Learn API docs or `dotnet/runtime`).
- Third-party: SIPSorcery (`sipsorcery-org/sipsorcery`), a C# library with WebRTC, ICE, STUN, SDP and data channels, pushed 2026-12-10, no GitHub release published via the Releases API (NuGet is the distribution). Its README states a license of "BSD 3-Clause License with an explicit prohibition on use by entities contributing to Israeli occupation or genocide", and GitHub reports the license as `NOASSERTION`/"Other". The README says it targets .NET Framework 4.6.1 and all .NET Core and .NET versions. Not evaluated for NativeAOT, trimming, or browser WASM.
- In the browser, .NET code reaches `RTCPeerConnection` only through JS interop (section 8).

### Server-side implications
- A server participating in WebRTC must implement or embed ICE, DTLS, SCTP and SDP signaling (signaling transport is not defined by WebRTC; a WebSocket or HTTP channel is typical but unspecified by the specs).
- ICE "lite" (RFC 8445 section 2.5) exists for agents with a public IP: it uses only host candidates and does not run connectivity checks, only answers them.

## 4. WebTransport

### Standards status
- W3C: Candidate Recommendation Snapshot, 30 July 2026, "will remain a Candidate Recommendation at least until 30 October 2026"; exit criteria require two independent interoperable implementations. Source: [W3C WebTransport](https://www.w3.org/TR/webtransport/).
- IETF: `draft-ietf-webtrans-http3` is version 17 (2026-11-02), In WG Last Call, intended status Proposed Standard, not yet an RFC; `draft-ietf-webtrans-overview` is cited as -13 (2026-07-06). Source: [IETF datatracker](https://datatracker.ietf.org/doc/draft-ietf-webtrans-http3/). Related published RFCs: HTTP/3 (RFC 9114), HTTP Datagrams (RFC 9297), QUIC datagrams (RFC 9221).

### Browser support
Source: MDN BCD `api/WebTransport.json` (commit `6176be2`, 2026-12-10) and [MDN WebTransport API](https://developer.mozilla.org/en-US/docs/Web/API/WebTransport_API), which lists it as "Baseline 2026, Newly available" (works across latest browsers since March 2026).
- Core API: Chrome 97, Firefox 114, Safari 26.4 (Edge, Opera, Android Chrome, Samsung, WebView mirror Chrome; Safari iOS mirrors Safari).
- `datagrams`, `createBidirectionalStream`, `incomingBidirectionalStreams`: same versions as core.
- `serverCertificateHashes` option: Chrome 100, Firefox 125, Safari 26.4.
- `requireUnreliable` option: Firefox 114, Safari 26.4, Chrome "false" in BCD. `reliability` attribute: Chrome 157, Firefox 114, Safari 26.4. `congestionControl` option in constructor: Chrome false, Firefox 114, Safari 26.4.
- `createSendGroup`: Chrome 159, Firefox 155, Safari 26.4. `getStats`: Chrome 160, Firefox 158, Safari 26.4.
- Firefox `createUnidirectionalStream` is flagged partial (returns `WritableStream`, not `WebTransportSendStream`).
- Available in Web Workers; secure context only; URL must be `https:` with explicit port (MDN, W3C IDL `[Exposed=(Window,Worker), SecureContext]`).

### Reliability and ordering
- Datagrams: unreliable, unordered (MDN; W3C `WebTransportDatagramDuplexStream` with `maxDatagramSize`, `incomingMaxAge`, `outgoingMaxAge`, buffer limits).
- Streams: reliable and ordered per stream; many unidirectional or bidirectional streams per session without cross-stream head-of-line blocking; stream priorities and send groups.
- The client can fall back to HTTP/2: the spec has `reliability` values `"pending" | "reliable-only" | "supports-unreliable"`, a static `supportsReliableOnly`, and a `requireUnreliable` constructor option to refuse reliable-only transports.

### Connection and certificate facts
- Normal path: a certificate trusted by the browser. Alternative: `serverCertificateHashes` (SHA-256 hashes). Per the W3C spec "custom certificate requirements", the certificate must be X.509v3, use an allowed public key algorithm (must include ECDSA P-256), be within its validity period, and have a total validity period "MUST NOT exceed two weeks". `serverCertificateHashes` cannot be used with `allowPooling`.
- WebTransport is client-to-server over HTTP/3 (QUIC over UDP); there is no peer-to-peer or NAT traversal component.
- Chrome 147 added a Local Network Access gate to `WebTransport` (`local_network_access` BCD entry); Firefox and Safari false. Details not investigated.

### .NET availability
- Server: Kestrel has an experimental WebTransport over HTTP/3 implementation (introduced as preview in .NET 7). Per `dotnet/aspnetcore` `docs/WebTransport.md`: it implements "most of the WebTransport draft-02 specification, except for datagrams", requires `EnablePreviewFeatures` plus the runtime option `Microsoft.AspNetCore.Server.Kestrel.Experimental.WebTransportAndH3Datagrams`, and the default Kestrel dev certificate cannot be used. That doc was last modified 2025-05-20.
- Open issues on `dotnet/aspnetcore` (checked 2026-12-10): "Adding datagrams support to WebTransport" (#42784, Backlog); "WebTransport PR follow-ups" (#42788, Backlog); WebTransport over HTTP/2 (#42785, open); Kestrel uses the pre-RFC H3_DATAGRAM codepoint `0xffd277` instead of RFC 9297's `0x33` and requires the `sec-webtransport-http3-draft02` header, so non-Chrome RFC-conformant clients are rejected (#70384, opened 2026-11-07); a stream-leak/stall after 100 streams (#70395); an extended-CONNECT-before-SETTINGS abort (#71066, 2026-12-09). SignalR WebTransport support: #39583 open.
- Client: `dotnet/runtime` #43641 "Add support for WebTransport" is open, milestone "Future". No .NET client API exists.
- In the browser, .NET reaches `WebTransport` only through JS interop (section 8).

## 5. Raw UDP

- `System.Net.Sockets` (`Socket`, `UdpClient`) is fully available on Windows, Linux, macOS, iOS and tvOS targets. For the `-browser` target the assembly is built as a platform-not-supported stub (`GeneratePlatformNotSupportedAssemblyMessage` for `browser`; source files excluded), same on `main` and `release/11.0`. A `-wasi` target exists. Source: `dotnet/runtime` `src/libraries/System.Net.Sockets/src/System.Net.Sockets.csproj`.
- Browsers expose no raw UDP to web content; the only UDP-based browser APIs are WebRTC and WebTransport (via QUIC).
- Reliability, ordering, fragmentation, congestion control, encryption and authentication are all application responsibility. No NAT traversal facility is provided in the .NET BCL (no STUN/ICE types found).
- NAT facts: ICE (RFC 8445) is "a protocol for NAT traversal for UDP-based communication" using STUN (RFC 8489) for server-reflexive discovery and TURN (RFC 8656) relays as fallback; a server with a public address needs no traversal.

## 6. System.Net.Quic

Source: [QUIC support in .NET](https://learn.microsoft.com/en-us/dotnet/fundamentals/networking/quic/quic-overview) (updated 2024-11-18), [Troubleshoot QUIC issues](https://learn.microsoft.com/en-us/dotnet/fundamentals/networking/quic/quic-troubleshooting) (updated 2025-11-25), MsQuic [platform doc](https://github.com/microsoft/msquic/blob/main/docs/Platforms.md).

- Public API since .NET 7 (preview features in 7 and 8); stable (no longer preview) since .NET 9. Types: `QuicListener`, `QuicConnection`, `QuicStream` (derives from `Stream`). `QuicStream.Priority` (0 highest to 255 lowest, default 127; HTTP/3 priority, RFC 9218) is new in .NET 11.
- Implemented on MsQuic (MIT licensed, native C; latest release v2.6.5, 2026-12-08), so it is a native dependency.
- Windows: Windows 11 or Windows Server 2022 or later (Schannel TLS 1.3); `msquic.dll` ships with the .NET runtime. MsQuic with Schannel does not support 0-RTT. An OpenSSL build of MsQuic could run on Windows 10 but is not part of what .NET ships.
- Linux: `libmsquic` must be installed (Microsoft package repo, or Alpine 3.21+ distro repo); depends on OpenSSL 3 or 1.1 and `libnuma1`. .NET 7+ requires libmsquic 2.2+. MsQuic on Linux uses OpenSSL with QUIC support (the platform doc notes a QUIC-capable OpenSSL fork requirement).
- macOS: partial support via Homebrew `libmsquic` and `DYLD_FALLBACK_LIBRARY_PATH`. iOS, tvOS and the browser build System.Net.Quic as platform-not-supported (`release/11.0` TFMs: windows, linux, osx, freebsd plus a PNSE flavor for everything else; `main` additionally lists ios/tvos explicitly as PNSE). Source: `dotnet/runtime` `src/libraries/System.Net.Quic/src/System.Net.Quic.csproj`.
- Always check `QuicConnection.IsSupported` / `QuicListener.IsSupported` (false when libmsquic or TLS 1.3 is missing).
- Reliability: QUIC streams (reliable, ordered per stream, no cross-stream head-of-line blocking). The QUIC unreliable datagram extension (RFC 9221) is supported by MsQuic but not exposed in .NET: `dotnet/runtime` #53533 "QUIC Datagram API" is open, milestone 12.0.0, no assignee; a maintainer first put it tentatively in 11.0 (2026-01-19) then moved it to the next release (2026-02-25: "mandatory for WebTransport over H/3"). The .NET 11 libraries "what's new" page lists no datagram API. A duplicate proposal (#123418) was closed in favour of #53533.
- Server hosting facts: the listener always binds a dual-stack wildcard socket regardless of the specified address and matches by address and ALPN; on Linux MsQuic uses `SO_REUSEPORT` so a second listener on the same port silently shares traffic; on Windows listening can fail with `QUIC_STATUS_ADDRESS_IN_USE` due to excluded UDP port ranges. Also: QUIC "may be even blocked by some networking components" (Microsoft docs).
- RFC 9221 properties (for reference): DATAGRAM frames are unreliable, not retransmitted, congestion controlled, no flow control, cannot be fragmented, size bounded by the peer's `max_datagram_frame_size` and path MTU.

### HTTP/3 in Kestrel (relevant to WebTransport hosting)
Source: [Kestrel HTTP/3](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/http3?view=aspnetcore-11.0) (updated 2026-12-03).
- HTTP/3 is "fully supported in .NET 7 or later" but not enabled by default; set `HttpProtocols.Http1AndHttp2AndHttp3` and HTTPS. Depends on MsQuic; if requirements are missing Kestrel disables HTTP/3 and falls back.
- Discovery is via the `alt-svc` header, so the first request normally uses HTTP/1.1 or HTTP/2. Browsers do not accept self-signed certificates on HTTP/3 (including the Kestrel dev certificate).
- .NET 11: Kestrel can process HTTP/3 requests without waiting for the control stream's SETTINGS frame.

## 7. NAT traversal and hosting summary

| Transport | Client-to-dedicated-server | Peer-to-peer |
|---|---|---|
| WebSocket | Outbound TCP from the client (HTTP/1.1 upgrade, or HTTP/2 CONNECT); no NAT traversal protocol involved | Not applicable |
| WebTransport | Outbound UDP (QUIC) on the server's HTTPS port; browser trusted cert or cert hash; no NAT work for client-to-server | Not applicable (client-server only) |
| WebRTC data channel | ICE needed even for client-server; STUN and possibly TURN servers, or a public-IP ICE-lite server | Supported via ICE (STUN/TURN); signaling channel must be provided separately |
| Raw UDP | Client NAT is usually fine outbound; server needs open UDP port | No built-in traversal; application must implement STUN/hole punching |
| System.Net.Quic | As raw UDP/QUIC; native-only; TLS 1.3 cert needed | No traversal facility in .NET |

Server ports and processes: WebSocket and WebTransport (HTTP/3) can share Kestrel and the HTTPS port number (TCP for WebSocket, UDP for QUIC). Kestrel HTTP/3 and System.Net.Quic need MsQuic present on the server host, so a Linux server container needs `libmsquic` installed and UDP port exposed.

## 8. Reaching browser transports from .NET in the browser

- `System.Net.Sockets` and `System.Net.Quic` are platform-not-supported on `browser` (section 5, 6). Only `ClientWebSocket` (and `HttpClient`, which uses fetch; not investigated) are implemented over browser APIs.
- For WebRTC and WebTransport, the route is `[JSImport]`/`[JSExport]` interop (`System.Runtime.InteropServices.JavaScript`) with a hand-written JS shim. Source: [JS [JSImport]/[JSExport] interop in .NET WebAssembly](https://learn.microsoft.com/en-us/aspnet/core/client-side/dotnet-interop/?view=aspnetcore-11.0) (updated 2026-12-02).
  - JS `Promise` marshals to/from `Task`.
  - `Span` and `ArraySegment` marshal to a JS `MemoryView` without copying the underlying memory. A `Span` `MemoryView` is valid only for the duration of the interop call, so a .NET method returning `Span` cannot be exported. An `ArraySegment` `MemoryView` survives the call and pins the .NET array until `dispose()` is called. Per the doc, `MemoryView` can only be instantiated by the .NET WebAssembly runtime, so a JS method cannot be imported as a .NET method with a `Span` or `ArraySegment` parameter (the doc's type tables list these as not supported for some directions; consult them for exact cases).
  - .NET 11 adds more direct marshalling for `float[]`, `Span<float>`, `ArraySegment<float>`.
- .NET 11 WASM context: NativeAOT publish for WASM and CoreCLR-on-WebAssembly are both described in the .NET 11 runtime "what's new" ([updated 2026-12-10](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime)); WebCIL loading and other WASM improvements are listed. Whether JSImport interop is trim/NativeAOT-safe for the engine's needs was not verified here.
- Browser WebRTC and WebTransport APIs are exposed to Workers (WebTransport per spec `[Exposed=(Window,Worker)]`; WebRTC `RTCDataChannel` transferable per W3C spec). Whether .NET WASM can run in or call from a worker in the engine's configuration was not investigated.

## 9. Checks against non-V1 platforms (facts only)

- macOS: `System.Net.Quic` is only partially supported (Homebrew libmsquic); WebSocket, raw UDP supported. Safari WebTransport arrives in 26.4; Safari WebRTC data channels since 11.
- iOS/tvOS: `System.Net.Quic` is platform-not-supported (PNSE flavor); `System.Net.Sockets` is supported; web-view-based JS APIs are outside .NET.
- Consoles: not researched (vendor SDKs).

## 10. Not verified / gaps

- The W3C WebRTC spec text on `maxPacketLifeTime` and `maxRetransmits` both being set (TypeError) was not located in the fetched text; it is commonly documented but not confirmed here.
- Exact data-channel max message size and real-world interop for large messages: only spec defaults (65536 if SDP attribute absent) and the RFC 8831 16 KB interleaving guidance were verified.
- Whether any browser blocks WebTransport `serverCertificateHashes` for non-localhost origins, and Chrome's Local Network Access behavior (BCD Chrome 147): not investigated.
- MDN BCD values come from `mdn/browser-compat-data` on `main` as of commit `6176be2` (2026-12-10); Edge and some Chromium-derivative entries are "mirror" of Chrome. BCD was not cross-checked against each vendor's release notes.
- SIPSorcery: capabilities taken from its README only; no build, NativeAOT, trimming, or WASM test performed. License text above is as quoted from the README.
- Third-party WebTransport or QUIC-datagram libraries for .NET (e.g. forks mentioned in `dotnet/runtime` #53533) were not evaluated; those are not primary sources.
- Native WebRTC libraries (e.g. libdatachannel) and Rust/Go options were not researched; they would break the managed-first constraint unless specially approved.
- `HttpClient` HTTP/3 and fetch streaming in the browser: not investigated.
- Windows UDP-specific socket quirks and server-side UDP performance (e.g. `RecvFrom` batching, `SocketAsyncEventArgs`) were not researched.
- Whether .NET 11 in the browser supports multithreading for the networking receive loops (`WasmEnableThreads`): not investigated.
