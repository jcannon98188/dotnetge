using System;
using DotNetGE.Conformance.Net;
using DotNetGE.Net.WebSocket.Conformance.Host;

return TransportConformance.Run(args, () => new WebSocketHarness(), Console.Out);
