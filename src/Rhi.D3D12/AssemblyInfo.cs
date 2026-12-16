using DotNetGE;
using DotNetGE.Rhi;

// The D3D12 Backend implements the Unstable Backend SPI (ADR 0030).
[assembly: UnstableApi]

// The D3D12 Backend is Baseline-only in V1, like the Vulkan Backend: it publishes no optional Feature (ADR 0022).
[assembly: BackendFeatures()]
