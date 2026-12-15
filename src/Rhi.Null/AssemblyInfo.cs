using DotNetGE;
using DotNetGE.Rhi;

// The Null Backend implements the Unstable Backend SPI and exposes the Command Stream (ADR 0030).
[assembly: UnstableApi]

// The null Backend publishes every Feature of the V1 list (ADR 0022), so a Requirement check against it never fails at build time.
[assembly: BackendFeatures(
    Feature.DepthClipControl, Feature.Depth32FloatStencil8, Feature.TextureCompressionBc, Feature.TimestampQuery, Feature.IndirectFirstInstance,
    Feature.Float32Filterable, Feature.Float32Blendable, Feature.Rg11B10UfloatRenderable, Feature.ClipDistances, Feature.DualSourceBlending,
    Feature.PersistentMappedStaging)]
