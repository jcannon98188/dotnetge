using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Audio;
using DotNetGE.Ecs;
using DotNetGE.Gui;
using DotNetGE.Gui.Layout;
using DotNetGE.Hosting;
using DotNetGE.Input;
using DotNetGE.Net;
using DotNetGE.Physics2D;
using DotNetGE.Systems;

namespace CrateDash;

/// <summary>What a Launcher or a Case chooses about one Crate Dash session; the defaults are a player at a keyboard with the HUD on and no audio device and no network.</summary>
public sealed class CrateDashOptions
{
    /// <summary>True when the Input Service's Actions drive the Hero (a player at a keyboard or a pad). False when something else does: <see cref="CrateDashHost.Drive"/>, or a Server's Clients.</summary>
    public bool LocalInput { get; set; } = true;

    /// <summary>Called first thing in every Input Phase with what the Platform Layer handed the Frame: a recorder notes the Frame here.</summary>
    public Action<PlatformService>? OnInput { get; set; }

    /// <summary>Where sound goes. Null means the Game makes no sound (the cues are still counted).</summary>
    public IAudioBackend? AudioBackend { get; set; }

    /// <summary>
    /// Systems that run beside the host's own, which is how a Launcher that has a screen adds what draws the Game (engine-v1-build/59): a Render System over the Graphics Service. The Game has no picture
    /// of its own and nothing in the rules reads these, so a Game without them (a Server, a Recording replay) is the same Game.
    /// </summary>
    public IReadOnlyList<SystemDescriptor>? ExtraSystems { get; set; }

    /// <summary>The Server whose Clients drive the Hero and are told the world; the host brings its Systems and attaches it. Null for a Game that is not a Server.</summary>
    public NetworkServer? Server { get; set; }
}

/// <summary>
/// The Crate Dash Game as every Launcher runs it (ADR 0029): the rules of <see cref="CrateRules"/>, plus what joins them to the machine: the Input bridge that turns Actions into what
/// the Hero is asked to do, the HUD (a GUI tree with a restart button and two bars), the audio cues and, for a Server, the network. The host adds no state of its own that a World
/// Snapshot would need: everything the rules know is in Components.
/// </summary>
public sealed class CrateDashHost : IDisposable
{
    /// <summary>The Fixed Update rate of the Game.</summary>
    public const int Hz = CrateRules.Hz;

    /// <summary>The author id of the HUD's restart button.</summary>
    public const int RestartButtonId = 1;

    /// <summary>The author id of the HUD's score bar.</summary>
    public const int ScoreBarId = 2;

    /// <summary>The author id of the HUD's clock bar.</summary>
    public const int ClockBarId = 3;

    /// <summary>The most the score bar shows.</summary>
    public const float ScoreBarMaximum = 300f;

    private readonly CrateDashOptions _options;
    private readonly ActionStates? _actions;
    private readonly List<ReceivedMessage<DriveRequest>> _inbox = [];
    private readonly AudioClip _collectCue = Tone(880, 0.12);
    private readonly AudioClip _jumpCue = Tone(440, 0.12);
    private readonly AudioClip _endCue = Tone(220, 0.4);
    private int _move;
    private bool _jump;
    private bool _restart;
    private int _netMove;
    private bool _netJump;
    private int _seenCollected;
    private int _seenJumps;
    private int _seenState;

    /// <summary>Creates the Game with the module's Systems and the host's.</summary>
    /// <param name="gameOptions">How time is stepped; <see cref="DefaultOptions"/> for a Game that is played.</param>
    /// <param name="options">What this session adds; null means a player at a keyboard.</param>
    public CrateDashHost(GameOptions gameOptions, CrateDashOptions? options = null)
    {
        _options = options ?? new CrateDashOptions();
        Gui = new GuiService();
        if (_options.AudioBackend is { } backend)
        {
            Audio = new AudioService(backend);
        }

        var systems = new List<SystemDescriptor>(GeneratedSystems.All)
        {
            new("CrateDash.Host.Input", Phase.Input, (_, _) => _options.OnInput?.Invoke(Game!.Services.Get<PlatformService>()), isExclusive: true),
            new("CrateDash.Host.Hud.Build", Phase.Startup, (world, _) => BuildHud(world), isExclusive: true),
            new("CrateDash.Host.Control", Phase.FixedUpdate, (world, _) => Control(world), isExclusive: true, before: ["CrateRules.Drive"]),
            new("CrateDash.Host.Hud", Phase.Update, (world, _) => UpdateHud(world), isExclusive: true),
            new("CrateDash.Host.Cues", Phase.Update, (world, _) => PlayCues(world), isExclusive: true),
        };
        systems.AddRange(Gui.Systems());
        if (_options.ExtraSystems is { } extra)
        {
            systems.AddRange(extra);
        }

        if (_options.Server is { } server)
        {
            systems.AddRange(server.Systems);
        }

        Game = new Game(systems, gameOptions);
        Gui.Attach(Game);
        _options.Server?.Attach(Game);
        if (_options.LocalInput)
        {
            _actions = Game.Input.Register(Game.World, GeneratedActions.All, BindingSet.Parse(CrateDashBindings.Defaults));
        }
    }

    /// <summary>The Game, for a Platform Layer to run.</summary>
    public Game Game { get; }

    /// <summary>The GUI Service of the HUD.</summary>
    public GuiService Gui { get; }

    /// <summary>The Audio Service, or null when the session has no <see cref="CrateDashOptions.AudioBackend"/>.</summary>
    public AudioService? Audio { get; private set; }

    /// <summary>
    /// Plays the cues through <paramref name="backend"/> from now on. A Launcher calls this once its Platform Layer is attached to the Game, because the Backend that suits a layer
    /// (<see cref="AudioBackends.ForPlatform"/>) needs the layer attached first, and a Game is made before the layer is. The host disposes the Audio Service it makes; the Backend stays with its owner.
    /// </summary>
    public void UseAudio(IAudioBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        Audio?.Dispose();
        Audio = new AudioService(backend);
    }

    /// <summary>The restart button of the HUD.</summary>
    public Entity RestartButton { get; private set; }

    /// <summary>The bar that shows the score.</summary>
    public Entity ScoreBar { get; private set; }

    /// <summary>The bar that shows how much of the round has gone.</summary>
    public Entity ClockBar { get; private set; }

    /// <summary>How many times the collect cue has played.</summary>
    public int CollectCues { get; private set; }

    /// <summary>How many times the jump cue has played.</summary>
    public int JumpCues { get; private set; }

    /// <summary>How many times the end-of-round cue has played.</summary>
    public int EndCues { get; private set; }

    /// <summary>Every Component the Game's Worlds hold: the module's, the physics and the HUD's. A Recording replay and a Snapshot restore are given these.</summary>
    public static IReadOnlyList<ComponentDescriptor> Components { get; } =
    [
        .. GeneratedComponents.All,
        .. DotNetGE.Physics2D.GeneratedComponents.All,
        .. DotNetGE.Gui.GeneratedComponents.All,
    ];

    /// <summary>The options of a Game that is played: 50 Fixed Updates a second, and a few more of them to catch up after a slow Frame.</summary>
    public static GameOptions DefaultOptions() => new() { FixedUpdatesPerSecond = Hz, MaxFixedUpdatesPerFrame = 5, Components = Components };

    /// <summary>Asks the Hero for what a player would: a direction (-1, 0 or 1), whether jump is held, and (once) a restart. It lasts until it is asked again. Used when <see cref="CrateDashOptions.LocalInput"/> is off.</summary>
    public void Drive(int move, bool jump = false, bool restart = false)
    {
        _move = move;
        _jump = jump;
        _restart |= restart;
    }

    /// <summary>The Entity of the Hero.</summary>
    public Entity FindHero()
    {
        var world = Game.World;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Hero.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                if (chunk.Count > 0)
                {
                    return chunk.Entities[0];
                }
            }
        }

        return default;
    }

    /// <summary>Where the crates are now (centres, half sizes), oldest archetype first: what a bot, or a test, steers by.</summary>
    public List<Visual> Crates()
    {
        var world = Game.World;
        var crates = new List<Visual>();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Crate.Descriptor) || !archetype.Has(Pose2D.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                for (var i = 0; i < chunk.Count; i++)
                {
                    var position = world.Get<Pose2D>(chunk.Entities[i]).Position;
                    crates.Add(new Visual { X = position.X, Y = position.Y, HalfWidth = 0.3f, HalfHeight = 0.3f, Kind = VisualKind.Crate });
                }
            }
        }

        return crates;
    }

    /// <summary>Everything there is to draw now: the <see cref="Visual"/> of every Entity that has one, in archetype order. What a renderer draws a sprite for, and what a Case checks the picture against.</summary>
    public List<Visual> Visuals()
    {
        var world = Game.World;
        var visuals = new List<Visual>();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(Visual.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                for (var i = 0; i < chunk.Count; i++)
                {
                    visuals.Add(world.Get<Visual>(chunk.Entities[i]));
                }
            }
        }

        return visuals;
    }

    /// <summary>Releases the Game, the Audio Service and (when this session owns one) nothing else: the Server and the Backend stay with whoever made them.</summary>
    public void Dispose()
    {
        Audio?.Dispose();
        Game.Dispose();
    }

    /// <summary>A short mono sine tone as a clip.</summary>
    private static AudioClip Tone(double hertz, double seconds)
    {
        const int rate = 48000;
        var samples = new short[(int)(rate * seconds)];
        for (var i = 0; i < samples.Length; i++)
        {
            var fade = 1.0 - ((double)i / samples.Length);
            samples[i] = (short)(Math.Sin(2 * Math.PI * hertz * i / rate) * fade * 12000);
        }

        return new AudioClip(samples, 1, rate);
    }

    private void Control(World world)
    {
        int move;
        bool jump;
        var restart = _restart;
        _restart = false;
        if (_options.Server is { } server)
        {
            _inbox.Clear();
            if (server.TakeMessages(_inbox) > 0)
            {
                var latest = _inbox[^1].Message;
                _netMove = latest.Move;
                _netJump = latest.Jump != 0;
                restart |= latest.Restart != 0;
            }

            move = _netMove;
            jump = _netJump;
        }
        else if (_actions is { } actions)
        {
            move = Math.Sign(actions.Get(Play.Move));
            jump = actions.Get(Play.Jump).Held;
            restart |= actions.Get(Play.Restart).Pressed;
        }
        else
        {
            move = _move;
            jump = _jump;
        }

        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (!archetype.Has(PlayerInput.Descriptor))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                for (var i = 0; i < chunk.Count; i++)
                {
                    ref var input = ref world.Get<PlayerInput>(chunk.Entities[i]);
                    input.Move = move;
                    input.Jump = jump ? 1 : 0;
                    if (restart)
                    {
                        input.Restart = 1;
                    }
                }
            }
        }
    }

    private void BuildHud(World world)
    {
        var row = LayoutStyle.Default;
        row.FlexDirection = FlexDirection.Row;
        var root = GuiNodes.CreateRoot(world, 420f, 40f, row);
        RestartButton = GuiNodes.Create(world, root, GuiRole.Button, Box(100f), id: RestartButtonId);
        ScoreBar = GuiNodes.Create(world, root, GuiRole.ProgressBar, Box(160f), id: ScoreBarId);
        world.Get<GuiValue>(ScoreBar) = new GuiValue { Value = 0f, Min = 0f, Max = ScoreBarMaximum };
        ClockBar = GuiNodes.Create(world, root, GuiRole.ProgressBar, Box(160f), id: ClockBarId);
        world.Get<GuiValue>(ClockBar) = new GuiValue { Value = 0f, Min = 0f, Max = CrateRules.RoundTicks };
    }

    private static LayoutStyle Box(float width)
    {
        var style = LayoutStyle.Default;
        style.Width = Length.Px(width);
        style.Height = Length.Px(40f);
        style.FlexShrink = 0f;
        return style;
    }

    private void UpdateHud(World world)
    {
        foreach (var e in Gui.Events)
        {
            if (e.Kind == GuiEventKind.Clicked && e.Id == RestartButtonId)
            {
                _restart = true;
            }
        }

        var hero = FindHero();
        if (hero.IsNull || !world.IsAlive(ScoreBar))
        {
            return;
        }

        var state = world.Get<Hero>(hero);
        world.Get<GuiValue>(ScoreBar).Value = state.Collected;
        world.Get<GuiValue>(ClockBar).Value = state.Ticks;
    }

    private void PlayCues(World world)
    {
        var hero = FindHero();
        if (!hero.IsNull)
        {
            var state = world.Get<Hero>(hero);
            if (state.Collected > _seenCollected)
            {
                Cue(_collectCue, ref _collectCueCount);
            }

            if (state.Jumps > _seenJumps)
            {
                Cue(_jumpCue, ref _jumpCueCount);
            }

            if (state.State == 1 && _seenState == 0)
            {
                Cue(_endCue, ref _endCueCount);
            }

            _seenCollected = state.Collected;
            _seenJumps = state.Jumps;
            _seenState = state.State;
            CollectCues = _collectCueCount;
            JumpCues = _jumpCueCount;
            EndCues = _endCueCount;
        }

        Audio?.Update(Game);
    }

    private int _collectCueCount;
    private int _jumpCueCount;
    private int _endCueCount;

    private void Cue(AudioClip clip, ref int count)
    {
        count++;
        Audio?.Play(clip);
    }
}
