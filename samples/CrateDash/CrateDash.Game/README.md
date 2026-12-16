# CrateDash.Game

The Game of Crate Dash, the sample game of the V1 build (ticket 55, ADR 0029): a small 2D platformer in which the Hero runs right, jumps the gaps and collects crates before the round clock runs out. Every Launcher of the sample (desktop, browser, dedicated Server) runs this one assembly; it holds no platform code.

- Role: the portable `<Name>.Game` of ADR 0029. It uses the packages end to end: Components, Systems and Input Actions with their generators (Core), rigid bodies and a fixed step (Physics2D), the score and clock bar and the Restart button (Gui), cue sounds through the Audio Service (Audio), and the Network Server and Client with generated Network Messages (Net).
- `CrateDashHost` builds the Game for any Launcher (`DefaultOptions`, `UseAudio` for the Backend a Launcher picks once its Platform Layer is attached). `CrateDashClient` is the Network Client end. `CrateRules` holds the rules as Systems and `Components` the data.
- What it does not do yet: draw. The engine has no Graphics Service to put pixels on a window yet (the Rhi Backends exist, the Renderer packages do not draw a Game), so the sample is logic, physics, GUI layout, audio cues, networking, hot reload and Recordings. The Cases and the lane check those.
- Its Recording, `tests/recordings/crate-dash/crate-dash-session.dnrec`, replays with matching World-hash checkpoints in the `DotNetGE.CrateDash.Cases` suite on every host.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Audio`, `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Gui`, `DotNetGE.Net`, `DotNetGE.Physics2D`
