---
kind: fix
packages: DotNetGE.Core
---
Structural changes no longer allocate: an archetype keeps the chunk it emptied last as a zeroed spare for its next growth, so an Entity that is created, given Components and destroyed in one frame costs no Chunk object and no 16 KB clear (ADR 0039). The `ecs` frame-time scene allocates nothing at 10,000, 100,000 and 400,000 Entities (it allocated 24 KB, 240 KB and 960 KB a frame) and its median frame time fell to 0.43, 0.40 and 0.50 of what it was on the same machine in the same sitting. Snapshots, World hashes and Recordings are unchanged. The public API does not change.
