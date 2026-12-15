---
kind: feature
packages: DotNetGE.Rhi, DotNetGE.Core
---
`DotNetGE.Rhi` adds the Requirement model of ADR 0022: the closed, append-only `Feature` enum (the 11 V1 Features plus `TextureCompressionAstc` and `TextureCompressionEtc2`, reserved by ADR 0033) and the 35-value `Limit` enum, with `FeatureNames` and `LimitNames` for their kebab-case and WebGPU names. A Renderer or Game declares what it needs as assembly attributes: `[assembly: RequireFeature(Feature.ClipDistances)]`, `[assembly: RequireFeature(Feature.TimestampQuery, Optional = true)]` and `[assembly: RequireLimit(Limit.MaxStorageBuffersPerShaderStage, 10)]`; a Backend publishes `[assembly: BackendFeatures(...)]`. `RequirementSet` is the merged result and `FeatureSet` is the Features a Device was created with. `Limits` now carries all 35 Baseline values.

`DotNetGE.Core` adds the Start-up Failure model: `ReasonCode` (`no-gpu-api`, `no-suitable-adapter`, `feature-missing`, `limit-too-low`, `device-lost`, `version-mismatch`, `boot-failed`), `StartupFailure` with its structured detail and `StartupFailedException`.
