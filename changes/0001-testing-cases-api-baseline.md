---
kind: feature
packages: DotNetGE.Testing.Cases
---
`DotNetGE.Testing.Cases` now declares its public API in `PublicAPI.Unshipped.txt`: the Case model, runner and converters. From here on the API analyzer enforces the file, and any change to it needs a Change Fragment.
