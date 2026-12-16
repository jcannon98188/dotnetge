using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Systems;

namespace DotNetGE.Net;

/// <summary>
/// How a <see cref="NetworkClient"/> predicts (ADR 0005, ADR 0013): which Systems form the Prediction Set it runs ahead of the Server for the Entities that carry <see cref="Predicted"/>.
/// Prediction is value-only and automatic: the Client re-runs the set itself, and nothing else of the game is rewound.
/// </summary>
public sealed class PredictionOptions
{
    /// <summary>
    /// The game's Systems (for generated ones, <c>GeneratedSystems.All</c>): the Client builds a private Schedule from them and runs only <see cref="Set"/> out of it.
    /// The Client Game must not also run the Systems of the set itself, or Predicted Entities would move twice a tick; give the Client Game the Systems that are not in the set.
    /// </summary>
    public IReadOnlyList<SystemDescriptor>? Systems { get; set; }

    /// <summary>The name of the Prediction Set: the System Set whose Systems the Client runs for every tick it predicts and re-runs when it reconciles.</summary>
    public string? Set { get; set; }

    /// <summary>
    /// How many ticks the Rewind Ring keeps; 60 by default, a second at the default 60 Hz. A state that acknowledges a tick the ring no longer holds is applied without re-running anything:
    /// the Predicted Entities snap to the Server's values.
    /// </summary>
    public int RewindDepth { get; set; } = RewindRing.DefaultDepth;

    /// <summary>The executor to run the Prediction Set on; null runs it serially on the calling thread. Pass the executor the Client Game uses to run its own Systems the same way.</summary>
    public ISystemExecutor? Executor { get; set; }
}
