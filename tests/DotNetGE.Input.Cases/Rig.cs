using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;
using DotNetGE.Systems;

namespace DotNetGE.Input.Cases;

/// <summary>What the Avatar Entity of the test Game has accumulated from its Actions: the World state a Recording's hash checkpoints cover.</summary>
[Component]
public partial struct Avatar
{
    public int Ticks;
    public int Frames;
    public int MoveX;
    public int MoveY;
    public int LookX;
    public int LookY;
    public int Throttle;
    public int Jumps;
    public int JumpTicks;
    public int Fires;
    public int Confirms;
}

/// <summary>Every Action of the test Game as one Fixed Update or Variable Update saw it.</summary>
public readonly record struct Sample(
    long Timestamp,
    ButtonState Jump,
    ButtonState Fire,
    ButtonState Confirm,
    ButtonState Cancel,
    Vector2 Move,
    Vector2 Look,
    float Throttle)
{
    /// <summary>The Action State of the Game as it is now, stamped with <paramref name="timestamp"/>.</summary>
    public static Sample Of(ActionStates actions, long timestamp, int player = 0) => new(
        timestamp,
        actions.Get(Gameplay.Jump, player),
        actions.Get(Gameplay.Fire, player),
        actions.Get(Menu.Confirm, player),
        actions.Get(Menu.Cancel, player),
        actions.Get(Gameplay.Move, player),
        actions.Get(Gameplay.Look, player),
        actions.Get(Gameplay.Throttle, player));
}

/// <summary>
/// The Game the Input Cases use, with no Platform Layer attached: a 50 Hz Game (a Fixed Update is 20 ms) whose Avatar Entity accumulates what its Actions say
/// (so a Recording's World hash covers the Actions) and whose probe Systems note the Action State of every Fixed Update and every Variable Update.
/// </summary>
public sealed class TestGame
{
    /// <summary>The Fixed Update rate of the test Game.</summary>
    public const int Hz = 50;

    private Entity _avatar;

    /// <summary>Creates the Game. With <paramref name="register"/> the Actions are registered at once; otherwise call <see cref="Register"/>.</summary>
    public TestGame(GameOptions options, bool register = true, string bindings = TestBindings.Defaults, int? players = null)
    {
        Game = new Game(
        [
            new SystemDescriptor("Avatar.Startup", Phase.Startup, (world, _) =>
            {
                _avatar = world.Create();
                world.Add(_avatar, new Avatar());
            }),
            new SystemDescriptor("Probe.Input", Phase.Input, (_, _) =>
            {
                InputPhases++;
                InputPhaseNote?.Invoke();
                InputPhaseWork?.Invoke(this);
            }),
            new SystemDescriptor("Probe.Fixed", Phase.FixedUpdate, (world, _) =>
            {
                if (Actions is not { } actions)
                {
                    return;
                }

                var sample = Sample.Of(actions, Game!.Input.TickSnapshot.TimestampTicks);
                Ticks.Add(sample);
                if (actions.PlayerCount > 1)
                {
                    SecondTicks.Add(Sample.Of(actions, sample.Timestamp, 1));
                }

                ref var avatar = ref world.Get<Avatar>(_avatar);
                avatar.Ticks++;
                avatar.MoveX += Hundredths(sample.Move.X);
                avatar.MoveY += Hundredths(sample.Move.Y);
                avatar.LookX += Hundredths(sample.Look.X);
                avatar.LookY += Hundredths(sample.Look.Y);
                avatar.Throttle += Hundredths(sample.Throttle);
                avatar.Jumps += sample.Jump.Pressed ? 1 : 0;
                avatar.JumpTicks += sample.Jump.Held ? 1 : 0;
                avatar.Fires += sample.Fire.Pressed ? 1 : 0;
                avatar.Confirms += sample.Confirm.Pressed ? 1 : 0;
            }),
            new SystemDescriptor("Probe.Update", Phase.Update, (world, _) =>
            {
                if (Actions is not { } actions)
                {
                    return;
                }

                var frame = Sample.Of(actions, Game!.Input.FrameSnapshot.TimestampTicks);
                Frames.Add(frame);
                if (actions.PlayerCount > 1)
                {
                    SecondFrames.Add(Sample.Of(actions, frame.Timestamp, 1));
                }

                Gestures.AddRange(Game.Input.GestureEvents);
                PlayerChanges.AddRange(Game.Input.PlayerChanges);
                RebindResults.AddRange(Game.Input.RebindResults);
                ref var avatar = ref world.Get<Avatar>(_avatar);
                avatar.Frames++;
                Avatar = avatar;
            }),
        ], options);
        if (register)
        {
            Register(bindings, players);
        }
    }

    public Game Game { get; }

    public ActionStates? Actions { get; private set; }

    /// <summary>What the probe saw in each Fixed Update, in order.</summary>
    public List<Sample> Ticks { get; } = [];

    /// <summary>What the probe saw in each Variable Update, in order.</summary>
    public List<Sample> Frames { get; } = [];

    /// <summary>What the probe saw of the second Local Player (or remote player) in each Fixed Update, when the Action State has more than one player.</summary>
    public List<Sample> SecondTicks { get; } = [];

    /// <summary>What the probe saw of the second player in each Variable Update.</summary>
    public List<Sample> SecondFrames { get; } = [];

    /// <summary>Every Gesture of every Frame, in order.</summary>
    public List<GestureEvent> Gestures { get; } = [];

    /// <summary>Every change of device assignment of every Frame, in order.</summary>
    public List<PlayerChange> PlayerChanges { get; } = [];

    /// <summary>Every rebind result of every Frame, in order.</summary>
    public List<RebindResult> RebindResults { get; } = [];

    /// <summary>Runs in every Input Phase after the Input Service has routed the Frame, as a System that feeds input from elsewhere (the network, on-screen controls) would.</summary>
    public Action<TestGame>? InputPhaseWork { get; set; }

    /// <summary>How many Input Phases ran.</summary>
    public int InputPhases { get; private set; }

    /// <summary>Called first thing in every Input Phase: a recorder notes the Frame the Platform Service shows.</summary>
    public Action? InputPhaseNote { get; set; }

    /// <summary>The Avatar as the last Variable Update left it (a copy, so it outlives a Game that a replay has disposed).</summary>
    public Avatar Avatar { get; private set; }

    /// <summary>Registers the Actions of the default World with <paramref name="bindings"/> and returns their state.</summary>
    public ActionStates Register(string bindings = TestBindings.Defaults, int? players = null)
    {
        Actions = Game.Input.Register(Game.World, GeneratedActions.All, BindingSet.Parse(bindings), players);
        return Actions;
    }

    private static int Hundredths(float value) => (int)MathF.Round(value * 100f);
}

/// <summary>
/// A <see cref="TestGame"/> on the headless layer's virtual clock, with scripted input in milliseconds of virtual time and a note of every Frame so the session can be
/// turned into a Recording without the recorder (which a Release build does not have).
/// </summary>
public sealed class Rig : IDisposable
{
    private readonly List<RecordedFrame> _recorded = [];
    private (FrameRequest Request, InputEvent[] Events, char[] Text, byte[] Data)? _seen;

    /// <summary>Creates the Game and the layer. With <paramref name="register"/> the Actions are registered at once; otherwise call <see cref="Register"/>.</summary>
    public Rig(Action<GameOptions>? configure = null, bool register = true, string bindings = TestBindings.Defaults, int? players = null)
    {
        Options = new GameOptions { FixedUpdatesPerSecond = TestGame.Hz };
        configure?.Invoke(Options);
        Host = new TestGame(Options, register, bindings, players);
        Layer = new HeadlessPlatformLayer();
        Layer.Run(Host.Game);
        var platform = Host.Game.Services.Get<PlatformService>();
        Host.InputPhaseNote = () =>
        {
            var input = platform.Input;
            _seen = (platform.Request, input.Events.ToArray(), input.TextArena.ToArray(), input.DataArena.ToArray());
        };
    }

    public GameOptions Options { get; }

    public TestGame Host { get; }

    public Game Game => Host.Game;

    public HeadlessPlatformLayer Layer { get; }

    public InputService Input => Host.Game.Input;

    public ActionStates? Actions => Host.Actions;

    public List<Sample> Ticks => Host.Ticks;

    public List<Sample> Frames => Host.Frames;

    public List<Sample> SecondTicks => Host.SecondTicks;

    public List<Sample> SecondFrames => Host.SecondFrames;

    /// <summary>Virtual milliseconds as a time span, exactly.</summary>
    public static TimeSpan Ms(double milliseconds) => TimeSpan.FromTicks((long)Math.Round(milliseconds * TimeSpan.TicksPerMillisecond));

    /// <summary>Registers the Actions of the default World with <paramref name="bindings"/> and returns their state.</summary>
    public ActionStates Register(string bindings = TestBindings.Defaults, int? players = null) => Host.Register(bindings, players);

    /// <summary>Runs <paramref name="count"/> Frames of <paramref name="milliseconds"/> each, noting each for <see cref="Record"/>.</summary>
    public void Step(double milliseconds, int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            Frame(() => Layer.Step(Ms(milliseconds)));
        }
    }

    /// <summary>Runs one operation that may produce a Frame and, when it did, notes the Frame with the commands it issued and the World hash after it.</summary>
    public void Frame(Action operation)
    {
        _seen = null;
        var first = Layer.Commands.Count;
        operation();
        if (_seen is not { } seen)
        {
            return;
        }

        var commands = new PlatformCommand[Layer.Commands.Count - first];
        for (var i = 0; i < commands.Length; i++)
        {
            commands[i] = Layer.Commands[first + i];
        }

        _recorded.Add(new RecordedFrame(seen.Request, seen.Events, seen.Text, seen.Data, commands, WorldHash.Of(Game)));
    }

    /// <summary>The Recording of the Frames run so far; the Game must not have held any Entity before its first Frame (the Avatar is made by a Startup System).</summary>
    public Recording Record() => new(new RecordingStart(Options.FixedUpdatesPerSecond, Options.MaxFixedUpdatesPerFrame, default(ReadOnlyMemory<byte>)), _recorded.ToArray());

    /// <summary>Puts a document in the User Data Storage as an earlier session would have left it: the write is carried out with the Game's first Frame.</summary>
    public void Seed(string name, string text) => Game.Services.Get<PlatformService>().WriteStorage(StorageArea.UserData, name, System.Text.Encoding.UTF8.GetBytes(text));

    /// <summary>Scripts one input event at <paramref name="atMs"/> of virtual time.</summary>
    public void At(double atMs, InputEventKind kind, int a = 0, int b = 0, int c = 0, int d = 0) =>
        Layer.ScriptInput(Ms(atMs), new InputEvent(kind, Ms(atMs), a, b, c, d));

    public void KeyDown(double atMs, int scancode, int logical = 0) => At(atMs, InputEventKind.KeyDown, scancode, logical);

    public void KeyUp(double atMs, int scancode) => At(atMs, InputEventKind.KeyUp, scancode);

    public void Tap(double downMs, double upMs, int scancode)
    {
        KeyDown(downMs, scancode);
        KeyUp(upMs, scancode);
    }

    public void PointerMove(double atMs, int x, int y) => At(atMs, InputEventKind.PointerMove, x, y);

    public void PointerButton(double atMs, int button, bool down, int x, int y, int clicks = 1) =>
        At(atMs, down ? InputEventKind.PointerDown : InputEventKind.PointerUp, button - 1, x, y, clicks); // the platform numbers buttons from zero (primary), the Bindings from one (Left)

    public void PadButton(double atMs, int pad, int button, bool down) =>
        At(atMs, down ? InputEventKind.GamepadButtonDown : InputEventKind.GamepadButtonUp, pad, button);

    public void PadAxis(double atMs, int pad, int axis, int position) => At(atMs, InputEventKind.GamepadAxis, pad, axis, position);

    public void PadConnect(double atMs, int pad, int identity = 0) => At(atMs, InputEventKind.GamepadConnected, pad, identity);

    public void PadDisconnect(double atMs, int pad) => At(atMs, InputEventKind.GamepadDisconnected, pad);

    public void TouchDown(double atMs, int finger, int x, int y, int taps = 1) => At(atMs, InputEventKind.TouchDown, finger, x, y, taps);

    public void TouchMove(double atMs, int finger, int x, int y) => At(atMs, InputEventKind.TouchMove, finger, x, y);

    public void TouchUp(double atMs, int finger, int x, int y, int taps = 1) => At(atMs, InputEventKind.TouchUp, finger, x, y, taps);

    /// <summary>The Platform Commands of a kind the Game has issued so far, as the layer received them.</summary>
    public List<PlatformCommand> CommandsOf(PlatformCommandKind kind)
    {
        var found = new List<PlatformCommand>();
        foreach (var command in Layer.Commands)
        {
            if (command.Kind == kind)
            {
                found.Add(command);
            }
        }

        return found;
    }

    /// <summary>One character per sample for a button: <c>.</c> up, <c>P</c> pressed and held, <c>H</c> held, <c>R</c> released, <c>T</c> pressed and released in the same step.</summary>
    public static string Pattern(IEnumerable<Sample> samples, Func<Sample, ButtonState> pick)
    {
        var text = new StringBuilder();
        foreach (var sample in samples)
        {
            var state = pick(sample);
            text.Append(state.Pressed && state.Released ? 'T' : state.Pressed ? 'P' : state.Released ? 'R' : state.Held ? 'H' : '.');
        }

        return text.ToString();
    }

    public void Dispose() => Host.Game.Dispose();
}
