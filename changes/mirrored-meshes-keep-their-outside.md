---
kind: fix
packages: DotNetGE.Renderer3D
---
A mesh instance whose world matrix mirrors it (a negative determinant, for example a scale of -1 along one axis) is drawn with its outside again. The renderer culled such an instance's front faces, because the mirror reverses the winding of its triangles; it now draws it with a lit pipeline whose front face is clockwise, and does not merge it into an instanced draw with unmirrored instances of the same mesh. A double-sided material also gets the right face for its normal.
