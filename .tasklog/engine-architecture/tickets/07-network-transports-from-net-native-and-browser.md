---
kind: ticket
title: Network transports from .NET native and browser
status: resolved
type: research
created: 2026-12-11
updated: 2026-12-11T02:07:32Z
---

## Question

Which network transports can one game networking layer use across Windows, Linux and browser WASM from .NET 11? Cover WebSocket, WebRTC data channels, WebTransport (browser support and .NET availability), raw UDP, and System.Net.Quic, including what is reachable from .NET running in the browser, reliability/ordering options, NAT traversal, and server-side hosting implications. Primary sources only. Facts only.

## Answer

Key facts (researched 2026-12-10, .NET 11 GA; details and sources in branch `research/network-transports`, file `docs/research/07-network-transports.md`):

- WebSocket: built in on native (ClientWebSocket, Kestrel, also over HTTP/2) and in browser WASM (ClientWebSocket has a net11.0-browser target wrapping the JS WebSocket; many options are UnsupportedOSPlatform("browser")). TCP only: reliable and ordered, no unreliable mode.
- Raw UDP (System.Net.Sockets) and System.Net.Quic are platform-not-supported stubs on the browser target (checked on main and release/11.0). Browsers expose no raw UDP.
- System.Net.Quic: stable since .NET 9, streams only. QUIC datagrams (RFC 9221) are NOT exposed: dotnet/runtime #53533 is open, milestone 12.0.0, so not in .NET 11. Depends on native MsQuic: Windows 11 / Server 2022+ (Schannel TLS 1.3), Linux needs libmsquic + OpenSSL, macOS partial (Homebrew), iOS/tvOS/browser unsupported. Listener binds wildcard, SO_REUSEPORT behaviour on Linux.
- WebTransport: W3C Candidate Recommendation (2026-07-30); IETF draft-ietf-webtrans-http3 v17 in WG Last Call, not an RFC. Browsers: Chrome 97, Firefox 114, Safari 26.4 (Baseline 2026 newly available); datagrams (unreliable) plus reliable streams; HTTP/2 reliable-only fallback detectable via reliability/requireUnreliable; serverCertificateHashes allows self-signed ECDSA certs valid at most 2 weeks. Available in Workers. .NET: Kestrel server support is experimental (preview flag, draft-02, no datagrams, pre-RFC H3_DATAGRAM codepoint so non-Chrome RFC clients are rejected, several open bugs); no .NET client API (runtime #43641, milestone Future). Browser use from .NET only via JS interop.
- WebRTC data channels: per-channel ordered/unordered and reliable/partial (maxRetransmits or maxPacketLifeTime); SCTP/DTLS/ICE over UDP; browser support since Chrome 24, Firefox 22, Safari 11. No first-party .NET API; only third-party (SIPSorcery, license BSD-3 plus a use-prohibition clause, reported NOASSERTION by GitHub; not tested for AOT/WASM). Needs signaling plus ICE (STUN, TURN, or public-IP ICE-lite server) even client-server. Browser use from .NET only via JS interop.
- NAT traversal: ICE/STUN/TURN (RFC 8445/8489/8656) exist only inside WebRTC; .NET BCL has none for raw UDP/QUIC; WebTransport and WebSocket are client-to-server with no traversal.
- JS interop ([JSImport]/[JSExport]) is the only way .NET WASM reaches WebTransport or WebRTC: Promise maps to Task, Span/ArraySegment map to MemoryView (no copy).
- Hosting: Kestrel HTTP/3 needs MsQuic on the host, UDP port open, alt-svc discovery, browser-trusted cert (no self-signed). WebSocket needs only TCP.
- Not verified: AOT/trim safety of JSImport usage, SIPSorcery on NativeAOT/WASM, WASM worker/thread configuration, W3C TypeError rule for setting both maxRetransmits and maxPacketLifeTime, Chrome Local Network Access effect on WebTransport.
