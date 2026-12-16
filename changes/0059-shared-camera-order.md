---
kind: spi
packages: DotNetGE.Graphics, DotNetGE.Renderer2D, DotNetGE.Renderer3D, DotNetGE.Particles
---
The order the 2D, 3D and Particle Renderers draw their cameras in is one shared piece of code. `CameraOrder.Collect` (ascending `Camera.Order`, then Entity, cameras with an empty viewport left out) replaces the copy each Renderer carried, and `ICameraInput` is what a Renderer's camera input type (`SpriteCameraInput`, `MeshCameraInput`, `ParticleCameraInput`) implements to take part. Drawing order does not change.
