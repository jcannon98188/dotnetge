using System;
using DotNetGE.Conformance.Rhi;
using DotNetGE.Rhi.Null;

// The null Backend pretends to advertise texture-compression-bc, so the validation half of the BC Cases (a BC texture is whole blocks, a write is in whole blocks) runs here. A Backend that did not
// advertise it is what the MSTest adapter in DotNetGE.Rhi.Null.Tests runs, where the same Case sees BC textures refused.
return RhiConformance.Run(args, () => new NullBackend(new NullBackendOptions { Features = ["texture-compression-bc"] }), Console.Out);
