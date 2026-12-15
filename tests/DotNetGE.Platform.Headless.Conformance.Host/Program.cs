using System;
using DotNetGE.Conformance.Platform;
using DotNetGE.Platform.Headless.Conformance.Host;

return PlatformConformance.Run(args, () => new HeadlessHarness(), Console.Out);
