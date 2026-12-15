using System;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;

namespace DotNetGE.Recordings.Cases;

/// <summary>
/// The scripted session the Cases and the corpus generator play against the Tally Game on the headless layer: key presses and committed text at
/// scripted times, a Surface change, the lifecycle (a suspension and its resume), Storage writes the Game issues and their completions, and Quit.
/// </summary>
public static class Scenario
{
    /// <summary>One Frame of about 60 Hz on the virtual clock.</summary>
    public static readonly TimeSpan Frame = TimeSpan.FromTicks(166_667);

    /// <summary>How many Frames <see cref="Run"/> produces.</summary>
    public const int Frames = 29;

    /// <summary>Plays the session on <paramref name="layer"/>, a layer that has been given the Game and not yet stepped.</summary>
    /// <param name="layer">The layer to drive.</param>
    /// <param name="frame">Runs one operation that produces a Frame; a plain caller passes <c>operation => operation()</c>, a capturing one notes the Frame around it.</param>
    public static void Run(HeadlessPlatformLayer layer, Action<Action> frame)
    {
        layer.ScriptInput(TimeSpan.FromMilliseconds(30), new InputEvent(InputEventKind.KeyDown, TimeSpan.FromMilliseconds(30), 65));
        layer.ScriptText(TimeSpan.FromMilliseconds(50), "hi");
        layer.ScriptInput(TimeSpan.FromMilliseconds(100), new InputEvent(InputEventKind.KeyDown, TimeSpan.FromMilliseconds(100), 66));
        layer.ScriptInput(TimeSpan.FromMilliseconds(100), new InputEvent(InputEventKind.KeyUp, TimeSpan.FromMilliseconds(100), 66));

        for (var i = 0; i < 12; i++)
        {
            frame(() => layer.Step(Frame));
        }

        layer.Resize(800, 600, 2f);
        for (var i = 0; i < 6; i++)
        {
            frame(() => layer.Step(Frame));
        }

        // The final Suspending Frame, a stretch of time with no Frames, then the resume.
        frame(layer.Suspend);
        layer.Step(Frame);
        layer.Step(Frame);
        layer.Resume();
        for (var i = 0; i < 6; i++)
        {
            frame(() => layer.Step(Frame));
        }

        layer.ScriptInput(layer.Clock + Frame, new InputEvent(InputEventKind.KeyDown, layer.Clock + Frame, TallyGame.EscapeKey));
        for (var i = 0; i < 4; i++)
        {
            frame(() => layer.Step(Frame));
        }
    }
}
