---
kind: fix
packages: DotNetGE.Rhi.D3D12
---
The Direct3D 12 Backend no longer allocates for what a Frame records (ADR 0042). Each Command Encoder recorded into a new list that grew by doubling, so a Frame of thousands of draws or copies allocated about 280 bytes for each command in lists large enough to live on the large object heap, which cost a gen1 and a gen2 collection every Frame; the Backend now rents a block of command storage from a pool and hands it back when the Frame has been translated, and keeps its translator, its Frame record, its bind-group bookkeeping and its barrier lists from one Frame to the next. On the frame-time harness the meshes, sprites and particles scenes allocate about 1.9 KB, 1.2 KB and 2.1 KB a frame (they allocated 7.5 KB, 4.3 KB and 8.3 KB), at or below the Vulkan Backend's, with no gen1 or gen2 collection at any count. A Frame's pixels do not change: the Image goldens and Recordings pass without a re-record. The public API does not change.
