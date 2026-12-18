using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Input;
using DotNetGE.Systems;

namespace Stress3D;

/// <summary>What a Launcher or a Case chooses about one stress session; the defaults are a player at a keyboard.</summary>
public sealed class StressOptions
{
    /// <summary>True when the Input Service's Actions step the scale. False when something else does: <see cref="StressHost.RequestLevel"/>.</summary>
    public bool LocalInput { get; set; } = true;

    /// <summary>Called first thing in every Input Phase with what the Platform Layer handed the Frame: a recorder notes the Frame here.</summary>
    public Action<PlatformService>? OnInput { get; set; }

    /// <summary>
    /// Systems that run beside the host's own, which is how a Launcher that has a screen adds what draws the Game: a Render System over the Graphics Service. The Game has no picture of its
    /// own and nothing in the rules reads these, so a Game without them (a Recording replay) is the same Game.
    /// </summary>
    public IReadOnlyList<SystemDescriptor>? ExtraSystems { get; set; }
}

/// <summary>
/// The stress Game as every Launcher runs it (ADR 0029, ADR 0044): the rules of <see cref="StressRules"/>, plus what joins them to the machine: the Input bridge that turns the scale Actions
/// into a request for a level. The host keeps no state a World Snapshot would need: the level and the counts are the <see cref="Stage"/> Resource.
/// </summary>
public sealed class StressHost : IDisposable
{
    /// <summary>The Fixed Update rate of the Game.</summary>
    public const int Hz = StressRules.Hz;

    private readonly StressOptions _options;
    private readonly ActionStates? _actions;
    private int _requested;

    /// <summary>Creates the Game with the module's Systems and the host's.</summary>
    /// <param name="gameOptions">How time is stepped; <see cref="DefaultOptions"/> for a Game that is played.</param>
    /// <param name="options">What this session adds; null means a player at a keyboard.</param>
    public StressHost(GameOptions gameOptions, StressOptions? options = null)
    {
        _options = options ?? new StressOptions();
        var systems = new List<SystemDescriptor>(GeneratedSystems.All)
        {
            new("Stress3D.Host.Input", Phase.Input, (_, _) => _options.OnInput?.Invoke(Game!.Services.Get<PlatformService>()), isExclusive: true),
            new("Stress3D.Host.Control", Phase.FixedUpdate, (world, _) => Control(world), isExclusive: true, before: ["Stress3D.StressRules.Step"]),
        };
        if (_options.ExtraSystems is { } extra)
        {
            systems.AddRange(extra);
        }

        Game = new Game(systems, gameOptions);
        if (_options.LocalInput)
        {
            _actions = Game.Input.Register(Game.World, GeneratedActions.All, BindingSet.Parse(StressBindings.Defaults));
        }
    }

    /// <summary>The Game, for a Platform Layer to run.</summary>
    public Game Game { get; }

    /// <summary>The level the Game is on.</summary>
    public int Level => Game.World.GetResource<Stage>().Level;

    /// <summary>Every Component the Game's Worlds hold. A Recording replay and a Snapshot restore are given these.</summary>
    public static IReadOnlyList<ComponentDescriptor> Components { get; } = [.. GeneratedComponents.All];

    /// <summary>The options of a Game that is played: 50 Fixed Updates a second, and a few more of them to catch up after a slow Frame.</summary>
    public static GameOptions DefaultOptions() => new() { FixedUpdatesPerSecond = Hz, MaxFixedUpdatesPerFrame = 5, Components = Components };

    /// <summary>Asks for a level at the next Fixed Update, as a player's key would. A benchmark uses it to step the scale without a keyboard; it is not part of a Recording.</summary>
    public void RequestLevel(int level) => _requested = Levels.Clamp(level) + 1;

    /// <summary>Releases the Game.</summary>
    public void Dispose() => Game.Dispose();

    private void Control(World world)
    {
        var wanted = _requested;
        _requested = 0;
        if (_actions is { } actions)
        {
            var level = world.GetResource<Stage>().Level;
            if (actions.Get(Controls.ScaleUp).Pressed)
            {
                wanted = Levels.Clamp(level + 1) + 1;
            }
            else if (actions.Get(Controls.ScaleDown).Pressed)
            {
                wanted = Levels.Clamp(level - 1) + 1;
            }
        }

        if (wanted != 0)
        {
            world.SetResource(new StressInput { Wanted = wanted });
        }
    }
}
