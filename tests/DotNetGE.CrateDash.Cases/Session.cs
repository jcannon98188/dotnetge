using System;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Input;
using DotNetGE.Physics2D;
using DotNetGE.Platform.Headless;

namespace CrateDash.Cases;

/// <summary>
/// The scripted session the sample's Recording is made from (ADR 0020): nine seconds of a bot that chases the nearest crate with the A and D keys, jumps now and then with Space and,
/// after six seconds, clicks the HUD's restart button. It acts only through input events on the layer's virtual clock, so the same script gives the same Recording every time, whether
/// the Frames are noted from outside (<see cref="Rig"/>) or by the recorder (the corpus generator).
/// </summary>
public static class Session
{
    /// <summary>The Frames of the session: 450 Fixed Updates, nine seconds.</summary>
    public const int Frames = 450;

    private const int JumpEvery = 80;
    private const int JumpAt = 10;
    private const int JumpHeld = 3;
    private const int RestartAt = 300;

    /// <summary>Plays the session, or its first <paramref name="frames"/> Frames. <paramref name="frame"/> runs the operation that makes each Frame (the Rig notes the Frame around it; the recorder needs nothing).</summary>
    public static void Run(CrateDashHost host, HeadlessPlatformLayer layer, Action<Action> frame, int frames = Frames)
    {
        var step = Rig.Ms(Rig.FrameMs);
        var held = 0;
        for (var i = 0; i < frames; i++)
        {
            var at = layer.Clock + step;
            var want = Steer(host);
            if (want != held)
            {
                if (held != 0)
                {
                    layer.ScriptInput(at, new InputEvent(InputEventKind.KeyUp, at, held < 0 ? Keys.A : Keys.D));
                }

                if (want != 0)
                {
                    layer.ScriptInput(at, new InputEvent(InputEventKind.KeyDown, at, want < 0 ? Keys.A : Keys.D, 0));
                }

                held = want;
            }

            if (i % JumpEvery == JumpAt)
            {
                layer.ScriptInput(at, new InputEvent(InputEventKind.KeyDown, at, Keys.Space, 0));
            }
            else if (i % JumpEvery == JumpAt + JumpHeld)
            {
                layer.ScriptInput(at, new InputEvent(InputEventKind.KeyUp, at, Keys.Space));
            }

            if (i == RestartAt)
            {
                layer.ScriptInput(at, new InputEvent(InputEventKind.PointerMove, at, 50, 20));
                var down = at + TimeSpan.FromMilliseconds(1);
                layer.ScriptInput(down, new InputEvent(InputEventKind.PointerDown, down, 0, 50, 20, 1));
                var up = at + TimeSpan.FromMilliseconds(2);
                layer.ScriptInput(up, new InputEvent(InputEventKind.PointerUp, up, 0, 50, 20, 1));
            }

            frame(() => layer.Step(step));
        }
    }

    /// <summary>The direction the bot wants to run: toward the crate nearest the Hero along x, or still when it is close enough.</summary>
    private static int Steer(CrateDashHost host)
    {
        var hero = host.FindHero();
        if (hero.IsNull)
        {
            return 0;
        }

        var x = host.Game.World.Get<Pose2D>(hero).Position.X;
        var best = float.MaxValue;
        var target = x;
        foreach (var crate in host.Crates())
        {
            var distance = Math.Abs(crate.X - x);
            if (distance < best)
            {
                best = distance;
                target = crate.X;
            }
        }

        var dx = target - x;
        return Math.Abs(dx) < 0.2f ? 0 : Math.Sign(dx);
    }
}
