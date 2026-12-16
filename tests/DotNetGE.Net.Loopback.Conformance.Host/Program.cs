using System;
using DotNetGE.Conformance.Net;
using DotNetGE.Net.Loopback.Conformance.Host;

return TransportConformance.Run(args, () => new LoopbackHarness(), Console.Out);
