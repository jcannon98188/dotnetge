---
kind: feature
packages: DotNetGE.Core, DotNetGE.Platform.Headless
---
`DotNetGE.Core` adds the Input Service (ADR 0031, ADR 0033), run in the Input Phase of every Frame and reachable as `Game.Input`. Games declare Actions with `[ActionMap]` and `[ButtonAction]`, `[Axis1DAction]` and `[Axis2DAction]` attributes, the source generator turns them into typed handles, default Bindings are a JSON bindings document, and Actions are read as per-tick and per-Frame Action States (`ActionStates`, with `ButtonState` edges that hold across a Frame's Fixed Updates). The Input Service adds Local Players (devices assigned to slots, gamepads reclaiming their slot by identity), the Action Map stack (enable, push and pop, exclusive maps), rebinding (`BeginRebind`, `RebindResult`, `ApplyRebind`, `ResetBinding`) with Binding Overrides kept in User Data Storage, Gesture recognition in physical units (`GestureSettings`, thresholds in millimetres scaled by `PhysicalDpi`), consumption of presses by the GUI, and rumble and pointer lock as Platform Commands. A System can also inject Actions (`ActionStates.Inject`, `InjectTap`, `ClearInjected`), the one path remote input from the network and on-screen controls use, so injected input records and replays like device input. `GameOptions.Input` carries the `InputOptions`; the Input Event kinds gain gamepad, touch, wheel, pointer-delta and pointer-lock events, and a Recording stores a non-default surface density.

`DotNetGE.Core.Generators` adds `InputActionsGenerator` (diagnostics DNGEIN001 to DNGEIN007).

`DotNetGE.Platform.Headless` scripts the new input events (`ScriptInput`), adds `SetPhysicalDpi`, and answers rumble and pointer-lock Platform Commands, so recorded input drives Actions deterministically in a headless Game.
