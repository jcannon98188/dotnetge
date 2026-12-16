# DotNetGE.Bindings.D3D12

The Direct3D 12 and DXGI bindings the D3D12 Backend uses.

- Layer: `src/` (runtime).
- ADRs: 0007, 0008, 0009 (see `docs/adr/`).
- Target: net11.0.
- Hand-written for now. ADR 0007 has `tools/Tools.Bindgen` generate the D3D12 bindings from the pinned DirectX-Headers and hand-write only DXGI; `Tools.Bindgen` does not read those headers yet, so this project hand-writes both, limited to what the Backend calls: blittable structs and enums of `d3d12.h` and `dxgi1_4.h`, interface IIDs, and `delegate* unmanaged` calls through the vtable slots of each COM interface (`Com`, `Device`, `CommandList`, `Exports` and the others), with no `ComImport` and no marshalling. Replacing this with generated output is a follow-up that must keep the public surface the Backend uses.
- `tests/DotNetGE.Bindings.D3D12.Tests` checks the size and field offsets of every struct against the values the Windows headers define and runs the bindings against a real adapter (WARP) where one exists: a buffer through upload, default and readback heaps with a direct queue and a fence, descriptor heaps, root signatures and copyable footprints.
- The library is loaded by `DotNetGE.Rhi.D3D12`, not here.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
