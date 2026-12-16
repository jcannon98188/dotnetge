---
kind: feature
packages: DotNetGE.Net
---
Adds automatic value-only Client prediction and Server-side lag compensation (ADR 0005, ADR 0013). A game names its input Components (`NetworkClientOptions.InputComponents`, `NetworkServerOptions.InputComponents`) and gives a Client `PredictionOptions` (its Systems and the name of its Prediction Set). The Client then runs the set on its `Predicted` Entities every Fixed Update and sends the tick's input to the Server; the Server applies one tick of input per Fixed Update to the Entities a Connection owns (`NetworkServer.SetOwner`) and tells the Client in each state how far it got (`NetworkClient.InputAck`). A Client that receives a state rewinds its Rewind Ring, takes the Server's values and re-runs the set over its stored inputs (`Reconciliations`, `ReplayedTicks`, `PredictionSnaps`).

`NetworkServerOptions.LagCompensationTicks` turns on `NetworkServer.LagCompensation`, a history of replicated state per tick, so a hit check can read an Entity's Component as it was at the tick the shooter saw (`TryGet`); a tick older than the history is refused. The protocol version is now 2, so Clients and Servers of different builds are refused at the handshake.
