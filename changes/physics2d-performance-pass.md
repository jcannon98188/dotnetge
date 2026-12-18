---
kind: fix
packages: DotNetGE.Physics2D
---
The 2D physics step does less work that nobody reads: the Physics Scene no longer asks the engine to build its contact list every step (nothing in the ECS layer uses it; the engine's own `Step(dt)` still builds it for the Cases), and the Scene skips the Entity-order sort of its Body, Collider and Joint lists when the chunks already hold them in order. Both changes are bit-exact: the Box2D Oracle comparisons, the Recordings and the scalar and SIMD agreement pass without any tolerance changed or re-recorded. A new Case holds the steady-state step, in the engine and in the Scene, to zero allocated bytes. No public API changes; the changes are inside the internal engine and the derived Scene.
