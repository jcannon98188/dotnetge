# DotNetGE.Bindings.Vulkan.Tests

Tests of the committed Vulkan bindings and of the generator's handling of `vk.xml`.

- Role: CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0007, ADR 0020).
- What they check: the generator on small registry excerpts; the **drift check** (regenerating from the committed configuration and the pinned `vk.xml` must reproduce every committed file, so a changed generator or spec cannot slip in without its generated diff); and the generated struct layouts.
- The tests that run the bindings against a real driver are in `DotNetGE.Rhi.Vulkan.Tests`.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Bindings.Vulkan`, `DotNetGE.Tools.Bindgen`, `MSTest`
