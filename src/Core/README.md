# DotNetGE.Core

The ECS, Game host, Services, Command Buffers, Change Versions, Text Store, Platform Layer SPI types, Transform family and Input Service.

- Layer: `src/` (runtime).
- ADRs: 0001, 0002, 0003, 0011, 0013, 0016, 0018, 0031 (see `docs/adr/`).
- Target: net11.0.
- Implemented so far (engine-v1-build/04): the ECS core in `Ecs/`: generated Component descriptors (`IComponent`, `ComponentDescriptor`, produced by `DotNetGE.Core.Generators`), 64-bit generational `Entity` handles that detect stale use (`StaleEntityException`), archetype `Chunk` storage of unmanaged Components in 16 KiB blocks, the `World`, and `CommandBuffer` for deferred structural changes. Unsafe code is allowed in this project for chunk memory.
- Tests: `tests/DotNetGE.Core.Cases` (run on CoreCLR, NativeAOT and Mono WASM; random operation sequences against a naive reference model) and `tests/DotNetGE.Core.Tests` (golden generated-source tests).
- The rest of the scope above arrives with its own engine-v1-build tickets. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
