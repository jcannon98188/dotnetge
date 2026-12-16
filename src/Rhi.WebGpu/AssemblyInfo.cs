using DotNetGE;
using DotNetGE.Rhi;

// The browser Backend implements the Unstable Backend SPI (ADR 0030).
[assembly: UnstableApi]

// The Features WebGPU can offer (ADR 0022). persistent-mapped-staging is an engine Feature with no WebGPU counterpart, so it is not listed:
// a game that requires it gets the Reason Code feature-missing in the browser.
[assembly: BackendFeatures(
    Feature.DepthClipControl, Feature.Depth32FloatStencil8, Feature.TextureCompressionBc, Feature.TimestampQuery, Feature.IndirectFirstInstance,
    Feature.Float32Filterable, Feature.Float32Blendable, Feature.Rg11B10UfloatRenderable, Feature.ClipDistances, Feature.DualSourceBlending,
    Feature.TextureCompressionAstc, Feature.TextureCompressionEtc2)]
