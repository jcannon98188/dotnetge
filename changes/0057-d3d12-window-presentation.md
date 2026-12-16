---
kind: spi
packages: DotNetGE.Bindings.D3D12, DotNetGE.Rhi.D3D12
---
The Direct3D 12 Backend now presents to the desktop window (ADR 0008, ADR 0033). `D3D12Backend` implements `IPresentingBackend`: it makes a flip-model DXGI swapchain on the Win32 window of the Surface, remakes only the buffers when the same Surface changes size, makes a new swapchain on a new Surface generation, and drops it for a null or zero-size Surface after draining every Frame in flight. A present to a lost window (`DXGI_ERROR_INVALID_CALL`) is recoverable surface loss, not device loss; a minimised window (`DXGI_STATUS_OCCLUDED`) is not an error. The swapchain's buffer format is `Bgra8Unorm`.

`DotNetGE.Bindings.D3D12` gains the DXGI swapchain surface the Backend needs: `SwapChainDesc1`, `SwapEffect`, `SwapChainScaling`, `DxgiUsage`, `WindowAssociation`, `DxgiFactory.CreateSwapChainForHwnd` and `MakeWindowAssociation`, the `DxgiSwapChain` calls (`Present`, `GetBuffer`, `ResizeBuffers`, `GetCurrentBackBufferIndex`), `Iid.DxgiSwapChain3`, and the `DxgiError.InvalidCall` and `DxgiError.Occluded` results. The binding also covers `SetGraphicsRoot32BitConstant`, `Blend.SrcAlpha` and `Blend.InvSrcAlpha`, and `RootParameter.Num32BitValues`, which the Backend uses for alpha blending and the draw's first instance.

Alpha-blended draws now blend on Direct3D 12 as on Vulkan, and a draw's first instance is honoured: the Shader Compiler's DXIL backend adds a root constant (register b0 of space 4000) to `SV_InstanceID`, and the Backend sets it before each draw.

The dev Launcher takes `--backend vulkan|d3d12` (Windows) to run the Game on the Direct3D 12 Backend; Vulkan stays the default (ADR 0009).
