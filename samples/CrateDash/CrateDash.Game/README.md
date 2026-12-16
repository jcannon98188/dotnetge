# CrateDash.Game

The Game of Crate Dash, the sample game of the V1 build (ticket 55, ADR 0029): a small 2D platformer in which the Hero runs right, jumps the gaps and collects crates before the round clock runs out. Every Launcher of the sample (desktop, browser, dedicated Server) runs this one assembly; it holds no platform code.

- Role: the portable `<Name>.Game` of ADR 0029. It uses the packages end to end: Components, Systems and Input Actions with their generators (Core), rigid bodies and a fixed step (Physics2D), the score and clock bar and the Restart button (Gui), cue sounds through the Audio Service (Audio), and the Network Server and Client with generated Network Messages (Net).
- `CrateDashHost` builds the Game for any Launcher (`DefaultOptions`, `UseAudio` for the Backend a Launcher picks once its Platform Layer is attached). `CrateDashClient` is the Network Client end. `CrateRules` holds the rules as Systems and `Components` the data.
- Drawing: the Game holds no renderer. `CrateDashHost.Visuals()` reports what there is to draw (a position, a half size and a kind for each wall, crate and the Hero) and `CrateDashArt` makes the three images, so a renderer can draw it: `tests/DotNetGE.Images.Cases` does, offline, with the Renderer2D sprites and the HUD through the GUI Renderer on the Vulkan Backend. Two things are not there, for named reasons: a window or canvas to draw into, because the Graphics Service that owns the Device, the presentation target and swapchain recreation (ADR 0008, ADR 0010, ADR 0022) is not implemented (`src/Graphics` holds only its start-up check) and the engine's shaders are not precompiled for a published Launcher (ADR 0009); and sound in the browser Launcher, because the `Platform.Browser` worker host has no hook for the `dotnetge-audio` module and the page-side engine that `WebAudioBackend` needs. The desktop Launchers play the cues.
- Its Recording, `tests/recordings/crate-dash/crate-dash-session.dnrec`, replays with matching World-hash checkpoints in the `DotNetGE.CrateDash.Cases` suite on every host.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Audio`, `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Gui`, `DotNetGE.Net`, `DotNetGE.Physics2D`
