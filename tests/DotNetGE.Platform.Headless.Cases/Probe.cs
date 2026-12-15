using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace DotNetGE.Platform.Headless.Cases;

/// <summary>
/// A test Game whose one System per Phase appends a token to a shared trace: <c>S</c> Startup, <c>I</c> Input, <c>F</c> FixedUpdate,
/// <c>U</c> Update, <c>R</c> Render, <c>X</c> Shutdown. A Frame's trace is its externally visible behaviour: which Phases ran, how often, in what order.
/// </summary>
internal sealed class Probe : IDisposable
{
    public Probe(GameOptions? options = null, Action<World, Phase>? onSystem = null)
    {
        Game = new Game(Systems(Trace, onSystem), options);
        Layer = new HeadlessPlatformLayer();
        Layer.Run(Game);
    }

    public List<string> Trace { get; } = [];

    public Game Game { get; }

    public HeadlessPlatformLayer Layer { get; }

    /// <summary>The tokens recorded since the last call, as one string, and clears the trace.</summary>
    public string Take()
    {
        var text = string.Join(' ', Trace);
        Trace.Clear();
        return text;
    }

    public void Dispose() => Game.Dispose();

    public static SystemDescriptor[] Systems(List<string> trace, Action<World, Phase>? onSystem = null) =>
    [
        Make("Probe.Startup", Phase.Startup, "S", trace, onSystem),
        Make("Probe.Input", Phase.Input, "I", trace, onSystem),
        Make("Probe.Fixed", Phase.FixedUpdate, "F", trace, onSystem),
        Make("Probe.Update", Phase.Update, "U", trace, onSystem),
        Make("Probe.Render", Phase.Render, "R", trace, onSystem),
        Make("Probe.Shutdown", Phase.Shutdown, "X", trace, onSystem),
    ];

    private static SystemDescriptor Make(string name, Phase phase, string token, List<string> trace, Action<World, Phase>? onSystem) =>
        new(name, phase, (world, _) =>
        {
            trace.Add(token);
            onSystem?.Invoke(world, phase);
        });
}
