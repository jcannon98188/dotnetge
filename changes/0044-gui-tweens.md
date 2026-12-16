---
kind: spi
packages: DotNetGE.Gui, DotNetGE.Gui.Renderer
---
Adds GUI tweens (ADR 0012, ADR 0028). `DotNetGE.Gui` gains the `GuiTween` Component (opacity, offset or scale from one value to another over a duration, after an optional delay, with a named easing or a cubic Bezier from the shared sampling library), the `GuiTransform` Component that holds a node's offset and scale, the `GuiTweens` driver (`Start`, `ValueAt`, `Update`) and `GuiEventKind.TweenFinished`. `GuiService.Systems()` now also returns the tween System, which advances tweens by the Time Service's real `Delta`, so they run on unscaled time and are unaffected by game time scaling or pausing. A finished tween removes itself and leaves its end value. `DotNetGE.Gui.Renderer` draws a node and its subtree moved and scaled about its centre by its `GuiTransform`; layout and hit testing do not move. Style-state transitions declared in a Style come later.
