---
kind: feature
packages: DotNetGE.Core, DotNetGE.Core.Generators, DotNetGE.Platform.Headless
---
`DotNetGE.Core` adds Content Packs and the budgeted async Asset loader (all Unstable): `AssetId` (a 64-bit hash of the normalised asset path), `AssetRef<T>` and `AssetSetRef`, the read-only path-free `IContentArea`, the `AssetService` (request-counted Load and Unload of Assets and Asset Sets, a per-pump byte and upload budget, no automatic eviction under a Memory Warning), the `AssetLoader<T>` runtime loaders, and `ContentPackBuilder` for writing the pack format. A `Game` created with `GameOptions.ContentArea` owns an `AssetService` (`Game.Assets`) and pumps it at the start of every Frame. `DotNetGE.Core.Generators` adds the Asset catalog generator, which turns the content folder into typed `AssetRef<T>` constants so a wrong Asset type is a compile error. `DotNetGE.Platform.Headless` adds `MemoryContentArea` and `DirectoryContentArea`.
