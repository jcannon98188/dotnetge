using System;
using DotNetGE.Conformance.Platform;
using DotNetGE.Platform.Browser.Conformance.Host;

return PlatformConformance.Run(args, () => new BrowserHarness(new LoopbackBackend()), Console.Out);
