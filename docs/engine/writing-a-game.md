# Writing a game

This walkthrough builds the shape of a game from the one that exists in this repository, **Crate Dash** (`samples/CrateDash`), a 2D arcade game: run and jump with a Hero, collect falling crates for 30 seconds. It is small on purpose, and it exercises the ECS, the Input Service, 2D physics, the GUI, audio, networking, a desktop Launcher and a browser Launcher. Every snippet below is copied from the sample.

Read [Architecture](architecture.md) first for the Frame, and [The ECS](ecs.md) for the vocabulary.

## The projects

```text
samples/CrateDash/
    CrateDash.Game/               the Game Module: Components, Systems, the host. No window, no Backend.
    CrateDash.Presentation/       what draws it: sprites, sparks, the HUD. Shared by every Launcher that draws.
    CrateDash.Launcher.Windows/   a desktop Launcher (SDL3 window, Vulkan or D3D12, audio)
    CrateDash.Launcher.Linux/     the same file, built for linux-x64
    CrateDash.Launcher.Browser/   a browser Launcher (Mono AOT, WebGPU, WebAudio)
    CrateDash.Server/             a dedicated Server: the Game, headless, over UDP or WebSocket
```

The split is the point. `CrateDash.Game` references `DotNetGE.Core` (and the generators as an analyzer), `Physics2D`, `Gui`, `Audio` and `Net`. It has no Platform Layer and no Backend, so the same assembly runs on every platform and in the headless tests. Each Launcher adds a layer and a Backend, and the Presentation adds the Renderers.

## 1. Define Components

A Component is a `partial` unmanaged `struct` marked `[Component]`. These are three of Crate Dash's:

```csharp
[Component]
public partial struct PlayerInput
{
    /// <summary>-1 for left, 0 for none, 1 for right.</summary>
    public int Move;

    /// <summary>Non-zero while the jump button is held.</summary>
    public int Jump;

    /// <summary>Non-zero once the restart button was pressed; the Hero System takes it and clears it.</summary>
    public int Restart;
}

[Component]
[Replicated]
public partial struct Hero
{
    public int Ticks;
    public int Collected;
    public int Jumps;
    public int State;
    public int Restarts;
}

[Component]
public partial struct Crate
{
    public int Age;
    public int Value;
}
```

`[Replicated]` on `Hero` is all it takes for a network Client to see the score. `Hero.Ticks` is a count of Fixed Updates, kept in a Component because everything a rule knows is in Components, which is what lets the dev launcher Reload the rules and keep the World.

## 2. Declare Actions

The player's controls are Actions, not key codes. Crate Dash declares an Action Map and the generator makes the typed handles:

```csharp
[ActionMap("Play")]
[Axis1DAction("Move")]
[ButtonAction("Jump")]
[ButtonAction("Restart")]
public static partial class Play
{
}
```

The default Bindings are a JSON document in `CrateDashBindings.Defaults` (Move on A and D, the arrow keys and the left gamepad stick with a dead zone; Jump and Restart on their own inputs). The host registers them once, and a System reads the Actions each Fixed Update:

```csharp
_actions = Game.Input.Register(Game.World, GeneratedActions.All, BindingSet.Parse(CrateDashBindings.Defaults));
// ... in the control System:
move = Math.Sign(actions.Get(Play.Move));
jump = actions.Get(Play.Jump).Held;
restart |= actions.Get(Play.Restart).Pressed;
```

## 3. Write Systems

Gameplay is `[System]` methods. Here is the whole of the Hero's control System, which turns the `PlayerInput` Component into physics velocity. It runs in the FixedUpdate Phase, in a named Set, before the physics step:

```csharp
[System(Phase.FixedUpdate)]
[InSet(ControlSet)]
[Before(PhysicsSystemSets.Step2D)]
public static void Drive(ref Hero hero, ref PlayerInput input, ref Pose2D pose, ref Body2D body)
{
    if (input.Restart != 0)
    {
        hero = new Hero { Restarts = hero.Restarts + 1 };
        pose = Pose2D.At(new Vector2(0f, 0.5f));
        body.LinearVelocity = Vector2.Zero;
        input.Restart = 0;
        return;
    }

    if (hero.State != 0)
    {
        body.LinearVelocity = new Vector2(0f, body.LinearVelocity.Y);
        return;
    }

    hero.Ticks++;
    if (hero.Ticks >= RoundTicks)
    {
        hero.State = 1;
        return;
    }

    var move = input.Move < 0 ? -1 : input.Move > 0 ? 1 : 0;
    var velocity = new Vector2(move * RunSpeed, body.LinearVelocity.Y);
    if (input.Jump != 0 && global::System.MathF.Abs(velocity.Y) < 0.05f)
    {
        velocity.Y = JumpSpeed;
        hero.Jumps++;
    }

    body.LinearVelocity = velocity;
}
```

The System visits every Entity that has all four Components, which is the Hero. The parameter list is the Query and the access declaration at once: the generator turns the four `ref` parameters into four declared writes.

Spawning and removing Entities uses a Command Buffer, applied at a sync point:

```csharp
[System(Phase.FixedUpdate)]
[InSet(ControlSet)]
public static void Expire(ref Crate crate, Entity entity, CommandBuffer commands)
{
    if (++crate.Age > CrateLifeTicks)
    {
        commands.Destroy(entity);
    }
}
```

The crate spawner drops a crate every 30 Fixed Updates at a position from a seeded linear congruential generator held in a `Spawner` Component, so the same seed gives the same crates every run. That is what makes a Recording of the game replayable.

### Physics in the same Phase

The 2D physics step is a System Set, and the game orders itself around it with `[Before]` and `[After]`. The game wraps the step in a System of its own module so a Reload takes it along:

```csharp
[System(Phase.FixedUpdate)]
[InSet(PhysicsSystemSets.Step2D)]
[After(ControlSet)]
public static void Physics(World world) => PhysicsSystems2D.Step.Run(world, null);

[System(Phase.FixedUpdate)]
[InSet(ContactSet)]
[After(PhysicsSystemSets.Step2D)]
public static void Collect(World world)
{
    foreach (var contact in PhysicsQueries2D.ContactEvents(world))
    {
        if (contact.Kind != ContactEventKind.BeginContact)
        {
            continue;
        }

        Take(world, contact.ColliderA, contact.ColliderB);
        Take(world, contact.ColliderB, contact.ColliderA);
    }
}
```

The `World` parameter makes both Exclusive Systems, which run alone. `Collect` reads contact events by a query because the engine has no Events facility yet. The physics writes `Pose2D`, not a Transform, so a third System copies it into what the Renderer draws:

```csharp
[System(Phase.Update)]
public static void Mirror(in Pose2D pose, ref Visual visual)
{
    visual.X = pose.Position.X;
    visual.Y = pose.Position.Y;
}
```

## 4. Build the Game

The host class gathers the generated Systems and the few that need host fields, and builds a `Game`. The audio cues are generated Systems (`CrateCues.Detect` raises a `CueEvent` Event and counts in a `CueState` Resource, `CrateCues.Play` reads the Events and takes the Audio Service), so they are in `GeneratedSystems.All`:

```csharp
var systems = new List<SystemDescriptor>(GeneratedSystems.All)
{
    new("CrateDash.Host.Input", Phase.Input, (_, _) => _options.OnInput?.Invoke(Game!.Services.Get<PlatformService>()), isExclusive: true),
    new("CrateDash.Host.Hud.Build", Phase.Startup, (world, _) => BuildHud(world), isExclusive: true),
    new("CrateDash.Host.Control", Phase.FixedUpdate, (world, _) => Control(world), isExclusive: true, before: ["CrateRules.Drive"]),
    new("CrateDash.Host.Hud", Phase.Update, (world, _) => UpdateHud(world), isExclusive: true),
};
systems.AddRange(Gui.Systems());
```

then `Game = new Game(systems, gameOptions)`, with the options built as:

- `FixedUpdatesPerSecond = 50`, `MaxFixedUpdatesPerFrame = 5`;
- `Components`: the generated Components of the game, of `Physics2D` and of `Gui`, concatenated, so the World knows every Component layout (including for Snapshots and replication).

The generated lists are per assembly: `GeneratedSystems.All` and `GeneratedComponents.All` list what was declared in the project that the generator ran in, which is why the host adds `Gui.Systems()` and the physics Components by hand.

## 5. Run it headless

With a Game, the headless Platform Layer runs it with no window. This complete snippet was compiled against the sample (it uses the host's test helpers `Drive` and `FindHero`):

```csharp
using var host = new CrateDash.CrateDashHost(CrateDash.CrateDashHost.DefaultOptions(), new CrateDash.CrateDashOptions { LocalInput = false });
var crates = new HeadlessPlatformLayer();
crates.Run(host.Game);
host.Drive(move: 1);
for (var i = 0; i < 100; i++)
{
    crates.Step(TimeSpan.FromMilliseconds(20));
}

var hero = host.Game.World.Get<CrateDash.Hero>(host.FindHero());
```

This is what the Case suite of the sample does, and it is what the Recording of a session replays. Because time is only what the Frame Requests say, 100 steps of 20 ms is the same run on any machine.

## 6. Draw it

A Renderer is a set of Render Phase Systems. `CrateDash.Presentation` builds a `CrateDashScreen` from a `GraphicsService` and a font; the Launcher hands its `Systems` to the host through `CrateDashOptions.ExtraSystems`, adds the Graphics Service to the Game's Services so each Frame begins and ends the presentation, and attaches the host. It draws one `SpriteRenderer` sprite per `Visual`, a burst of gold sparks (Particles) per crate collected, and the GUI HUD over them. The HUD itself is built in the Game with `GuiNodes.CreateRoot` and `GuiNodes.Create` (a Button and a ProgressBar), because it is data in the World, and the Presentation only draws it. See [Rendering](rendering.md).

## 7. Add a Launcher

A desktop Launcher (`CrateDash.Launcher.Windows/Program.cs`) is about 200 lines, most of it flag parsing and the optional Backend setup. The core is:

```csharp
using var layer = new DesktopPlatformLayer(new DesktopOptions { Title = title, VideoDriver = driver, InitialWidth = 880, InitialHeight = 560 });

using var rendering = driver == "dummy" ? null : Rendering.TryCreate(d3d12, fontPath, message => Console.Error.WriteLine(message));
using var host = new CrateDashHost(CrateDashHost.DefaultOptions(), new CrateDashOptions { ExtraSystems = rendering?.Screen.Systems });
rendering?.Attach(host);
layer.Attach(host.Game);
using var audio = AudioBackends.ForPlatform(layer);
host.UseAudio(audio);

var clock = Stopwatch.StartNew();
for (; frames < maxFrames && !layer.QuitRequested; frames++)
{
    var started = clock.ElapsedMilliseconds;
    layer.Step();
    var spare = FrameMilliseconds - (clock.ElapsedMilliseconds - started);
    if (spare > 0)
    {
        Thread.Sleep((int)spare);
    }
}

host.Game.Shutdown();
```

Its flags are `--backend vulkan|d3d12`, `--font`, `--driver`, `--frames`, `--until-over` and `--title`. `--driver dummy` runs without a display or a sound device, which is how the build lane checks the published program. The Launcher catches `StartupFailedException` and prints it. When no adapter qualifies, it still runs the Game without drawing.

The browser Launcher (`CrateDash.Launcher.Browser`) is a project with `<DotNetGEBrowserLauncher>true</DotNetGEBrowserLauncher>` that publishes the same Game and Presentation over `Platform.Browser`, the WebGPU Backend and the WebAudio Backend (see [Platform layers](platform-layers.md#browser)). The browser HUD has no label, because the browser Launcher has no font to give the Presentation.

## 8. Make it multiplayer

`Hero` and `Visual` are `[Replicated]`, and `DriveRequest` is a `[NetMessage]` a Client sends each Frame with what its player is holding. The Server (`CrateDash.Server`) builds a `NetworkServer` over a Transport from `NetTransports.Create(kind)`:

```csharp
using var net = new NetworkServer(NetTransports.Create(kind), ServerOptions());
layer.Run(host.Game);
net.Listen(address);
```

with `ServerOptions()` giving the Components and `GeneratedNetMessages.All`. A Client Game (`CrateDashClient`, in the same Game Module) is built from the network client's Systems alone, attaches the client with `client.Attach(Game)` and sends a `DriveRequest`. The Server runs the rules, and a Client only draws the replicated `Visual`s it is sent. The Server takes `--transport udp|websocket`, `--address`, `--frames` and `--self-test`; a browser connects with WebSocket.

## What to take from it

- Keep the Game Module free of a window and a Backend, so a Server, a test and a Launcher all run the same assembly.
- Put game state in Components so Snapshots, Recordings, Reload and replication work without extra code, and seed anything random from a Component.
- Order Systems with Sets and `[Before]`/`[After]` rather than by name, and declare Components as `in` when you only read them, so the scheduler can parallelise.
- A System takes a Service, a Resource or an Event as a parameter (`in`/`ref`, `EventWriter<E>`, `EventReader<E>`), and the scheduler orders it by what it declares. Reach for a hand-written `SystemDescriptor` only when the body needs state the host owns.
- A Recording of a session plus a golden of its last Frame is a cheap end-to-end test: that is what `tests/DotNetGE.CrateDash.Cases` and the Crate Dash scene in `tests/DotNetGE.Images.Cases` do.

## Starting your own

There is no project template yet. Copy the shape of `samples/CrateDash`: a Game project referencing `Core` and the generators, a Launcher per platform referencing the Game, a Platform Layer and the Backends it needs, and the `Allowed references:` line in each README if the project lives in this repository. Out of tree, the Sdk package (`DotNetGE.Sdk`) turns on the AOT and trim analyzers and the banned-API list, and `DotNetGE.Launcher.Generators` produces the Requirements and the Boot Manifest. Nothing has been published to NuGet yet (see [Build and test](build-and-test.md#versioning-and-the-release-pipeline)), so today the only way to consume the engine is from a checkout.
