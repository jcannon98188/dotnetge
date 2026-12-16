# DotNetGE.Rhi.Vulkan

The Vulkan Backend: the reference Backend of the RHI (ADR 0008, ADR 0033).

- Layer: `src/` (runtime).
- ADRs: 0008, 0033 (see `docs/adr/`).
- Target: net11.0.
- Requires Vulkan 1.3 (dynamic rendering and synchronization2) and a graphics-and-compute queue. `VulkanAdapterSource` lists the adapters that qualify; `VulkanBackend` runs on the best one that meets the requested Limits (discrete before integrated before software), or the one `VulkanBackendOptions.AdapterName` names.
- Executes the RHI's recorded work and answers asynchronous readbacks when a Frame has finished on the GPU. One `vkQueueSubmit2` carries each Frame, and a fence per Frame keeps `CompletedFrameCount` truthful, which deferred destruction relies on.
- Presents to a Win32, Xlib or Wayland window through a swapchain (`IPresentingBackend`). Surface loss is recoverable; device loss is fatal and surfaces as `DeviceLostException`.
- Loads the Vulkan loader at run time (`vulkan-1.dll`, `libvulkan.so.1`, or MoltenVK) and fails with a message naming every place it looked. `DOTNETGE_VULKAN_VALIDATION=1` turns on the Khronos validation layer when it is installed.
- Passes the Backend Conformance Suite through `tests/DotNetGE.Rhi.Vulkan.Host` (`dotnet run`) and `tests/DotNetGE.Rhi.Vulkan.Tests` (MSTest). On a machine without a Vulkan adapter both skip, unless `DOTNETGE_REQUIRE_VULKAN=1`, which CI sets together with a software adapter (Mesa lavapipe).
- Known limits: every resource has its own memory allocation, there is no sub-allocator; new resources are not zero-filled; `CopyTextureToTexture` and 3D textures are outside the RHI's v1 surface.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Rhi`, `DotNetGE.Bindings.Vulkan`
