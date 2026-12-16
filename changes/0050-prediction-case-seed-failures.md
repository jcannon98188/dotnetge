---
kind: fix
packages: DotNetGE.Net
---
No behaviour of the package changed: the seed-dependent failures of the prediction Cases were faults in the Cases' own model (the order two Clients joined in, a stall that only the stalled Client lived through, and a Rewind Ring and input queue too small for a long retransmission stall), not in the package. One thing for games to know, by design (ADR 0013): the Client's input travels on the reliable ordered channel, so a packet lost several times in a row holds up every input behind it, and past the Rewind Ring depth (60 ticks by default) the Client snaps to the Server instead of re-running its inputs; past `NetworkServerOptions.MaxQueuedInputs` (64 by default) the Server drops the input that arrives in the burst afterwards. A game on a very lossy network can raise `PredictionOptions.RewindDepth` and `MaxQueuedInputs`.
