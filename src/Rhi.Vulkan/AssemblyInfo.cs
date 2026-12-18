using DotNetGE;
using DotNetGE.Rhi;

// The Vulkan Backend implements the Unstable Backend SPI (ADR 0030).
[assembly: UnstableApi]

// The one optional Feature the Vulkan Backend can offer is texture-compression-bc (ADR 0037), and only on an adapter that has it. A Requirement that names any other Feature
// fails at build time against it and the Game is told which Backend lacks it (ADR 0022).
[assembly: BackendFeatures(Feature.TextureCompressionBc)]
