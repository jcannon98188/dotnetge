using DotNetGE;
using DotNetGE.Rhi;

// The D3D12 Backend implements the Unstable Backend SPI (ADR 0030).
[assembly: UnstableApi]

// The one optional Feature the D3D12 Backend offers is texture-compression-bc (ADR 0040); a Requirement that names any other fails at build time against it (ADR 0022).
[assembly: BackendFeatures(Feature.TextureCompressionBc)]
