using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace DotNetGE.Gui;

/// <summary>
/// The GUI Service (ADR 0012, ADR 0031): it routes the Frame's input to the GUI trees of a World, keeps Focus, and lays the trees out. A Game creates one, adds <see cref="Systems"/> to its System list and
/// calls <see cref="Attach"/> on the Game it makes. Everything that must survive a Snapshot (Focus, hover, capture, scroll offsets, values) lives in Components; the Service keeps only the Events of the Frame
/// and the position of the pointer, so a Recording replayed on a fresh Game reaches the same state.
/// </summary>
[UnstableApi]
[Service]
public sealed class GuiService
{
    /// <summary>The name of the layout System <see cref="Systems"/> returns.</summary>
    public const string LayoutSystemName = "DotNetGE.Gui.Layout";

    private readonly List<GuiEvent> _events = [];
    private readonly List<Entity> _running = [];
    private Game? _game;
    private World? _world;
    private GuiRouter? _router;

    /// <summary>The Themes GUI trees take their looks from, by <see cref="GuiRoot.Theme"/>. They are Game configuration, not World state: a Snapshot holds the id, and the Game registers the Themes again when it starts.</summary>
    public GuiThemeSet Themes { get; } = new();

    /// <summary>The GUI Events of the Frame being run, in the order they happened. The list is cleared when the Frame's input is routed, so read it in the Frame's Phases and copy what you keep.</summary>
    public IReadOnlyList<GuiEvent> Events => _events;

    /// <summary>
    /// The Systems the GUI needs, both in the Update Phase: the tween System, which advances every <see cref="GuiTween"/> by the Time Service's real <c>Delta</c> (unscaled time, so a paused or slowed game
    /// clock never reaches it) and sends <see cref="GuiEventKind.TweenFinished"/> into <see cref="Events"/>, and the layout pass, which keeps every <see cref="GuiRect"/> current for the next Frame's routing and for drawing.
    /// </summary>
    public IReadOnlyList<SystemDescriptor> Systems() =>
    [
        new SystemDescriptor(
            GuiTweens.SystemName,
            Phase.Update,
            (world, _) => GuiTweens.Update(
                world,
                (_game ?? throw new InvalidOperationException("Attach the GuiService to the Game before running it.")).Services.Get<TimeService>().Delta.TotalSeconds,
                _events,
                _running),
            reads: [GuiNode.Descriptor],
            writes: [GuiTween.Descriptor, GuiLook.Descriptor, GuiTransform.Descriptor],
            isExclusive: true),
        new SystemDescriptor(
            LayoutSystemName,
            Phase.Update,
            (world, _) =>
            {
                var surface = (_game ?? throw new InvalidOperationException("Attach the GuiService to the Game before running it.")).Services.Get<PlatformService>().Request.Surface;
                var scale = surface.DisplayScale > 0f ? surface.DisplayScale : 1f;
                GuiLayoutPass.Compute(world, surface.Width / scale, surface.Height / scale);
            },
            reads: [GuiNode.Descriptor, GuiBox.Descriptor, GuiRoot.Descriptor],
            writes: [GuiRect.Descriptor, GuiScroll.Descriptor],
            isExclusive: true),
    ];

    /// <summary>Connects the Service to a Game: it takes the Game's Input Service's router, so a press the GUI consumes never reaches the Game, and it registers itself in the Game's Services.</summary>
    /// <param name="game">The Game.</param>
    /// <param name="world">The World that holds the GUI trees; the Game's first World when omitted.</param>
    public void Attach(Game game, World? world = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (_game is not null)
        {
            throw new InvalidOperationException("The GuiService is already attached to a Game.");
        }

        _game = game;
        _world = world ?? game.World;
        _router = new GuiRouter(game, _world, _events);
        game.Services.Add(this);
        game.Input.GuiRouter = _router.Route;
    }

    /// <summary>
    /// Tells an attached Service that the GUI trees are now in <paramref name="world"/>: a host that replaces the Game's World after the Service was attached (a development host swaps in a rebuilt World when it
    /// reloads the Game) calls this so the next Frame's input is routed to the trees of the new World. Focus, hover and capture live in the trees' Components and so come with the World; only the position of the
    /// pointer is forgotten until it moves.
    /// </summary>
    /// <param name="world">The World that holds the GUI trees from now on.</param>
    /// <exception cref="InvalidOperationException">The Service is not attached to a Game.</exception>
    public void UseWorld(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        var game = _game ?? throw new InvalidOperationException("Attach the GuiService to a Game before telling it which World to use.");
        if (ReferenceEquals(world, _world))
        {
            return;
        }

        _world = world;
        _router = new GuiRouter(game, world, _events);
        game.Input.GuiRouter = _router.Route;
    }
}
