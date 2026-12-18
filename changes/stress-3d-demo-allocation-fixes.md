---
kind: fix
packages: DotNetGE.Animation, DotNetGE.Rhi
---
Two per-call allocations the 3D stress demo found on its hot paths are gone. `AnimationClip` looks its cached binding for a skeleton up with `TryGetValue` before it falls back to `GetValue(key, Bind)`, which made a delegate from the method group on every call, so evaluating a pose in steady state allocates nothing. The RHI's bind-group state validation (`BindingState`, run once per `SetBindGroup`) reads a layout's entries by index and no longer builds a list, an enumerator and a sorting delegate for the common case of at most one dynamic binding, which a scene of hundreds of characters paid on every draw. Both are held by Cases, and no public API changes.
