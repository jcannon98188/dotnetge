---
kind: fix
packages: DotNetGE.Content.Build
---
The baker (build-time tooling, not a shipped package API) bakes textures: `TextureCompression` is an open set (BC, ASTC, ETC2, None) set per Target Profile on `BakeRequest`, with exactly one block format per profile. A managed, deterministic BC encoder writes BC7, BC5, BC4 and BC6H, and `TextureImporter` turns a PNG into a mipmapped `BakedTexture`. A profile that selects ASTC or ETC2, which have no encoder yet, fails the bake with `DNGEBK011`; an unknown name fails with `DNGEBK012`.
