namespace DotNetGE.Systems;

/// <summary>
/// A named stage of the Frame in which Systems run (ADR 0001, amended by ADR 0031). The Game host (a later ticket) decides how often each
/// Phase runs in a Frame; the scheduler orders and runs the Systems of one Phase at a time.
/// </summary>
public enum Phase
{
    /// <summary>Runs once before the first Frame.</summary>
    Startup = 0,

    /// <summary>Runs once per Frame, before the Fixed Updates, for input routing and gesture recognition.</summary>
    Input = 1,

    /// <summary>Runs zero or more times per Frame, once per Fixed Update step.</summary>
    FixedUpdate = 2,

    /// <summary>Runs once per Frame, after the Fixed Updates, and sees real elapsed time (the Variable Update).</summary>
    Update = 3,

    /// <summary>Runs once per Frame, after the Variable Update, to extract and draw.</summary>
    Render = 4,

    /// <summary>Runs once when the Game ends.</summary>
    Shutdown = 5,
}
