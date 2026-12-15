# One 3D-capable Transform family serves 2D and 3D, with opt-in interpolation

Every spatial Entity uses the same Transform Components, whether the game is 2D or 3D: a local Transform (position, rotation and scale) and a world Transform (the resolved matrix) that a propagation System computes each Frame from a parent link. A parent link is a Component holding an Entity handle, and children are found with a Query on it or through sibling links, never a managed child list (ADR 0002). A 2D Entity uses the same Components, with rotation about Z and Z as draw depth; there is no separate 2D Transform. World space is right-handed with Y up, a Camera looks down −Z, and one unit is one metre, which matches glTF so imported assets need no conversion. 2D world space has the same axes. Screen space (GUI, pointer positions, window coordinates) is in pixels with the origin at the top-left and Y down, and the Camera converts between the two. We chose one Transform family so a sprite can sit inside a 3D scene, a 3D object can be drawn in a 2D game, and one propagation System serves both, at the cost of a little extra storage per 2D Entity. MonoGame users will find Y up in 2D world space.

Smoothing between Fixed Updates is opt-in. An Entity with the interpolation Tag has its previous world Transform captured at each Fixed Update, and Renderers blend it with the current one by the Interpolation Alpha at render time; scale and position blend per component and rotation by quaternion slerp. Untagged Entities render at their latest state, and nothing else is interpolated. We chose opt-in because the previous copy costs memory and most scenery never moves.

## Considered Options

- **Separate 2D and 3D Transforms**: leaner 2D data, but converting between them, two propagation Systems, and no clean way to mix 2D and 3D.
- **A managed children list or a variable-length child array in a Component**: easy traversal, but Components are unmanaged and byte-copyable (ADR 0002), so Snapshots and netcode would need special cases.
- **Y down in 2D world space (MonoGame's convention)**: familiar to MonoGame users, but 2D and 3D would disagree about Y inside one World.
- **Interpolate every Entity**: no author action needed, but every static Entity pays storage and bandwidth for a copy it never uses.
- **Interpolate local Transforms, then propagate again for rendering**: more accurate for deep hierarchies, but costs a second propagation pass every Frame.

## Consequences

- The propagation System runs in the Update Phase before the Render Phase, and changes to parent links go through Command Buffers (ADR 0003).
- Transform Components are plain bytes, so Snapshots, replication and Reload treat them like any other Component (ADRs 0002, 0004, 0005).
- Spawning a Scene must remap parent links between Entity handles, which belongs to the asset pipeline.
- Large-world precision (very distant origins in single precision) is not addressed here.
- Amended by ADR 0028: an Entity attached to a skeleton Joint by a Socket is drawn from the Joint matrix and the root's interpolated world Transform and is never tagged for interpolation itself; gameplay and Physics see its latest world Transform.
