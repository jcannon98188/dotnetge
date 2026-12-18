using System;
using DotNetGE.Hosting;
using DotNetGE.Input;
using DotNetGE.Platform.Headless;

namespace Stress3D.Cases;

/// <summary>
/// The scripted session the sample's Recording is made from (ADR 0020, ADR 0044): five seconds in which a player steps the scale up three times with the Up key and down once with the Down
/// key, so the Recording passes through levels 0, 1, 2 and 3 and back to 2, building and removing hundreds of entities on the way. It acts only through input events on the layer's virtual
/// clock, so the same script gives the same Recording every time, whether the Frames are noted from outside (<see cref="Rig"/>) or by the recorder (the corpus generator).
/// </summary>
public static class Session
{
    /// <summary>The Frames of the session: 250 Fixed Updates, five seconds.</summary>
    public const int Frames = 250;

    /// <summary>The Frames at which the Up key is pressed, and the one at which the Down key is.</summary>
    public static readonly int[] UpAt = [40, 90, 140];

    /// <summary>The Frame at which the Down key is pressed.</summary>
    public const int DownAt = 200;

    /// <summary>How many Frames a key is held.</summary>
    public const int Held = 3;

    /// <summary>The level the session ends on.</summary>
    public const int FinalLevel = 2;

    /// <summary>Plays the session, or its first <paramref name="frames"/> Frames. <paramref name="frame"/> runs the operation that makes each Frame (the Rig notes the Frame around it; the recorder needs nothing).</summary>
    public static void Run(StressHost host, HeadlessPlatformLayer layer, Action<Action> frame, int frames = Frames)
    {
        ArgumentNullException.ThrowIfNull(host);
        var step = Rig.Ms(Rig.FrameMs);
        for (var i = 0; i < frames; i++)
        {
            var at = layer.Clock + step;
            var key = KeyAt(i);
            if (key != 0)
            {
                layer.ScriptInput(at, new InputEvent(InputEventKind.KeyDown, at, key, 0));
            }

            var release = KeyAt(i - Held);
            if (release != 0)
            {
                layer.ScriptInput(at, new InputEvent(InputEventKind.KeyUp, at, release));
            }

            frame(() => layer.Step(step));
        }
    }

    private static int KeyAt(int frame)
    {
        if (Array.IndexOf(UpAt, frame) >= 0)
        {
            return Keys.Up;
        }

        return frame == DownAt ? Keys.Down : 0;
    }
}
