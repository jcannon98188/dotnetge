namespace DotNetGE.Hosting;

/// <summary>
/// A Service that must act at the two edges of the Render Phase (ADR 0008): the Graphics Service acquires the Frame's backbuffer before the first Render System runs and
/// submits the Command Encoders they recorded, in System order, after the last one. The Game calls every registered Service that implements it, in registration order, so
/// the scheduler needs no special Systems at the ends of the Phase.
/// </summary>
[UnstableApi]
public interface IRenderBoundary
{
    /// <summary>Called once per Frame before the Render Phase of any World, with the Frame Request of the Frame.</summary>
    void BeginRender(in FrameRequest request);

    /// <summary>Called once per Frame after the Render Phase of every World.</summary>
    void EndRender();
}
