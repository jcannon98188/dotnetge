# DotNetGE.Rhi.Vulkan.Tests

Tests of the Vulkan Backend: a generated MSTest adapter runs the RHI Conformance Suite against it, and the tests written here cover what the shipped suite cannot: the mapping from Vulkan limits to RHI Limits, presentation to a hidden Win32 window (the backbuffer holds what was rendered), the Graphics Service presenting through them (resize, minimise, a lost surface with Frames in flight, the final Suspending Frame), surface loss and recovery through injected `VK_ERROR_SURFACE_LOST_KHR` and `VK_ERROR_OUT_OF_DATE_KHR`, and device loss as a fatal, clearly worded `DeviceLostException`.

- Role: CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0020, ADR 0021). The presentation tests need Windows; every Backend test is inconclusive on a machine without a Vulkan 1.3 adapter, unless `DOTNETGE_REQUIRE_VULKAN=1`, which makes that a failure.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Bindings.Vulkan`, `DotNetGE.Conformance.Rhi`, `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Rhi`, `DotNetGE.Rhi.Vulkan`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`, `MSTest`
