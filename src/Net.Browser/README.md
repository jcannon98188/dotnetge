# DotNetGE.Net.Browser

The browser WebSocket Transport (browser family).

- Layer: `src/` (runtime).
- ADRs: 0005, 0006 (see `docs/adr/`).
- Target: net11.0.
- Still empty on purpose. The browser's WebSocket Transport is `WebSocketTransport` in `DotNetGE.Net`: a client uses `ClientWebSocket`, which the .NET browser runtime implements over the browser's own WebSocket, so it needs no `[JSImport]` of ours, and `NetTransports.Supported` offers it alone in a browser (UDP and listening are not possible there). This package is where a JavaScript-side shim goes if a measurement ever shows the runtime's one is too slow or too heavy. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Net`
