using DotNetGE.Ecs;
using DotNetGE.Systems;

namespace DotNetGE.Net.Cases;

/// <summary>What a player is pressing this tick: the input Component a Client records, sends and replays (ADR 0005). It is not replicated.</summary>
[Component]
public partial struct MoveInput
{
    public float Dx;
    public float Dy;
}

/// <summary>A Component only the simulating side keeps (it is not replicated) and the Prediction Set writes, so reconciling must rewind it and not apply a tick twice.</summary>
[Component]
public partial struct Stamina
{
    public int Ticks;
}

/// <summary>A hit scan request: the tick of the state the shooter was looking at, and the point it aimed at.</summary>
[NetMessage]
public partial struct Fire
{
    public long ViewTick;
    public float AimX;
    public float AimY;
}

/// <summary>
/// The game's predicted rules, as real [System] methods in the System Set <c>Predict</c>: the Server runs them with everything else, a Client re-runs them for its own Predicted Entities.
/// Each tick a player moves by its input and gets a tick more tired, so the result depends on how many ticks were run and with which inputs.
/// </summary>
public static class PredictedMotion
{
    [System(Phase.FixedUpdate)]
    [InSet("Predict")]
    public static void Move(ref Position position, in MoveInput input)
    {
        position.X += input.Dx;
        position.Y += input.Dy;
    }

    [System(Phase.FixedUpdate)]
    [InSet("Predict")]
    public static void Tire(ref Stamina stamina)
    {
        stamina.Ticks += 1;
    }
}
