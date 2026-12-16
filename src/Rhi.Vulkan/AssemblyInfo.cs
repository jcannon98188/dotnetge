using DotNetGE;
using DotNetGE.Rhi;

// The Vulkan Backend implements the Unstable Backend SPI (ADR 0030).
[assembly: UnstableApi]

// The Vulkan Backend is Baseline-only in V1: it publishes no optional Feature, so a Requirement check that names a Feature fails at build time against it
// and the Game is told which Backend lacks it (ADR 0022).
[assembly: BackendFeatures()]
