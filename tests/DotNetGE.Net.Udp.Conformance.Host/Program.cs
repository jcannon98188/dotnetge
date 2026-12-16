using System;
using DotNetGE.Conformance.Net;
using DotNetGE.Net.Udp.Conformance.Host;

return TransportConformance.Run(args, () => new UdpHarness(), Console.Out);
