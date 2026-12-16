---
kind: spi
packages: DotNetGE.Bindings.D3D12, DotNetGE.Rhi.D3D12
---
`DotNetGE.Bindings.D3D12` adds the hand-written Direct3D 12 and DXGI bindings the Backend uses (blittable structs and enums, interface IIDs and `delegate* unmanaged` calls through COM vtable slots). `DotNetGE.Rhi.D3D12` adds `D3D12Backend`, `D3D12BackendOptions`, `D3D12AdapterSource`, `D3D12Policy` and `DxilModule`: the Direct3D 12 Backend, which consumes DXIL (one signed container per entry point, packed with `DxilModule.Pack`), passes the whole Backend Conformance Suite on WARP and on hardware, and treats device loss as fatal with a `DeviceLostException` that names the adapter. It has no presentation support yet, and Vulkan stays the Windows default Backend until the DXIL gates of ADR 0009 pass in CI (`D3D12Policy.IsWindowsDefaultBackend` is the one place that changes).
