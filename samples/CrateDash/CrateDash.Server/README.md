# CrateDash.Server

The dedicated Server of Crate Dash (ADR 0005, ADR 0029): a headless Launcher that runs the Game's rules in real time and serves Network Clients, published with NativeAOT.

- Role: `<Name>.Server`. `--transport udp|websocket` (UDP by default; a Network Server takes one transport, so a WebSocket server for browser Clients is a second process), `--address <address>` (defaults `udp://0.0.0.0:7777` and `ws://0.0.0.0:7778/`), `--frames <n>` to end the run after that much time, and `--self-test`, which runs a Client in the same process against the Server over a real socket and checks that what the Client holds down moves the Hero everyone sees.
- The `crate-dash` lane publishes it for the host's runtime and runs the self-test over UDP and over WebSocket on free ports.
- Ships: no, repo-only. Its published build goes into the sample's release-candidate archive.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `CrateDash.Game`, `DotNetGE.Platform.Headless`
