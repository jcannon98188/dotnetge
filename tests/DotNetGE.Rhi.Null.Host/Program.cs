using System;
using DotNetGE.Conformance.Rhi;
using DotNetGE.Rhi.Null;

return RhiConformance.Run(args, () => new NullBackend(), Console.Out);
