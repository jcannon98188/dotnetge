# The ECS

The ECS lives in `DotNetGE.Core` (`src/Core`), with its source generators in `DotNetGE.Core.Generators`. The decisions are [ADR 0001](../adr/0001-tick-driven-systems-first-game-host.md) (gameplay lives in Systems), [ADR 0002](../adr/0002-unmanaged-components-in-archetype-chunks.md) (unmanaged Components in archetype chunks), [ADR 0003](../adr/0003-generated-systems-with-declared-access-and-serial-equivalent-execution.md) (generated Systems, declared access, serial-equivalent execution), [ADR 0013](../adr/0013-change-versions-and-re-runnable-system-sets.md) (Change Versions and re-runnable System Sets) and [ADR 0018](../adr/0018-managed-data-lives-in-a-world-owned-store-of-immutable-values-freed-by-reachability.md) (the World-owned store of managed data).

## Worlds and Entities

A **World** is a self-contained set of Entities and the Systems that act on them. A **Game** has a default World (`Game.World`) and may hold more (`Game.AddWorld(systems)`); each has its own schedule.

An **Entity** is a 64-bit generational identity inside one World. Using a stale `Entity` (one whose slot was destroyed and reused) is detected and throws `StaleEntityException`; `World.IsAlive(entity)` asks without throwing. Entity handles belong to one World and are never sent over the network (a replicated Entity has a Network Id).

```csharp
var entity = world.Create();
world.Add(entity, new Position());
ref var position = ref world.Get<Position>(entity);   // a ref into the chunk
bool has = world.Has<Velocity>(entity);
world.Destroy(entity);
```

These are the direct `World` calls. Systems normally change structure through a Command Buffer instead (see below).

## Components

A **Component** is a plain, unmanaged `struct` marked `[Component]`. The generator gives it an `IComponent` implementation and a `ComponentDescriptor` (name, a stable 64-bit id hashed from the name, size, and the settable fields), and lists every descriptor of an assembly in `<AssemblyName>.GeneratedComponents.All`. A struct with no instance fields is a **Tag** (size 0).

```csharp
using DotNetGE.Ecs;

[Component]
public partial struct Position
{
    public float X;
    public float Y;
}
```

Rules the generator enforces ([ADR 0002](../adr/0002-unmanaged-components-in-archetype-chunks.md)):

| Rule | Diagnostic |
| --- | --- |
| The struct and every type containing it must be `partial`, and it cannot be a ref struct. | `DNGECO001` |
| It must be unmanaged. Managed data lives in a Service or the World's Text Store and is referred to by a handle. | `DNGECO002` |
| It cannot be generic, private or protected, or nested in such a type. | `DNGECO003`, `DNGECO004` |
| Two Components may not hash to the same stable id. | `DNGECO005` |

Fields that refer to something else have their own kinds: `Entity`, `TextHandle` and `AssetRef<T>`. Text is never held in a Component, only a `TextHandle` into the World's Text Store; an asset is referred to by `AssetRef<T>`, which carries only the Asset Id. `[Replicated]` marks a Component the Server sends to Clients (see [Net](services.md#net)).

Storage is by **archetype**: every distinct set of Components has an archetype, and its Entities live in 16 KiB **chunks** of raw memory, one column per Component. `World.ArchetypeCount`, `GetArchetype(i)`, `Archetype.ChunkCount`, `GetChunk(c)` and `chunk.Entities` expose this for code that walks the World by hand. The Crate Dash host does so in `FindHero`. An archetype that empties its last chunk keeps it as a zeroed spare for its next growth ([ADR 0039](../adr/0039-an-archetype-keeps-the-one-chunk-it-emptied-last-as-a-zeroed-spare-and-a-block-on-the-free-list-is-always-all-zero.md)), so Entities that come and go every frame cost no allocation; the spare is not in `ChunkCount` and no query or Snapshot sees it.

## Systems

A **System** is a static method marked `[System(Phase)]`. The generator turns it into a `SystemDescriptor` with its declared reads and writes and a generated loop over the matching archetypes and chunks, and lists the assembly's descriptors, sorted by full name, in `<AssemblyName>.GeneratedSystems.All`. Gameplay logic lives in Systems, not in overrides on the Game.

The method's parameters are its **Query** and its other inputs:

| Parameter | Meaning |
| --- | --- |
| `ref T` | A Component the System may write. The System visits every Entity that has it. |
| `in T` | A Component the System only reads. |
| `Entity` | The Entity being visited. |
| `CommandBuffer` | A buffer to record structural changes into. |
| `World` | Whole-World access. This makes an **Exclusive System**, which runs alone and cannot have a Query or filters (`DNGECO014`). |
| `in S`, `ref S` | A Service marked `[Service]`: shared (`in`) or exclusive (`ref`). `in S?` and `ref S?` tolerate a Game that did not register it. |
| `in R`, `ref R` | A Resource (an unmanaged `[Resource]` struct): read or write. The System runs once, not once per Entity. |
| `EventWriter<E>`, `EventReader<E>` | An Event (an unmanaged `[Event]` struct): send it, or read what was sent. |

`[With<T>]` and `[Without<T>]` add Components an Entity must have or lack without reading them. `[Changed<T>]` narrows the Query to chunks whose `T` column was written since the System last ran (see Change Versions). A Tag cannot be accessed as data (`DNGECO015`). Other diagnostics are `DNGECO010` (the method must be a public or internal static void non-generic method), `DNGECO011` (unsupported parameter) and `DNGECO012` (a Component declared twice). `DNGECO013` is contradicting `With` and `Without`. The Service, Resource and Event diagnostics are listed under Services, Resources and Events below.

This complete program was compiled against the packages in this repository. It spawns one Entity in the Startup Phase, moves it in every Fixed Update, and steps the Game with the headless Platform Layer:

```csharp
using System;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Systems;

[Component]
public partial struct Position { public float X; public float Y; }

[Component]
public partial struct Velocity { public float X; public float Y; }

public static class Movement
{
    [System(Phase.Startup)]
    public static void Spawn(CommandBuffer commands)
    {
        var entity = commands.Create();
        commands.Add(entity, new Position());
        commands.Add(entity, new Velocity { X = 1f });
    }

    [System(Phase.FixedUpdate)]
    public static void Move(ref Position position, in Velocity velocity)
    {
        position.X += velocity.X / 50f;
        position.Y += velocity.Y / 50f;
    }
}

public static class Program
{
    public static void Main()
    {
        var options = new GameOptions { FixedUpdatesPerSecond = 50, Components = GeneratedComponents.All };
        using var game = new Game(GeneratedSystems.All, options);
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);

        for (var i = 0; i < 100; i++)
        {
            layer.Step(TimeSpan.FromMilliseconds(20));
        }

        Console.WriteLine($"{game.Services.Get<TimeService>().FixedUpdateCount} Fixed Updates, {game.World.EntityCount} Entity");
    }
}
```

The project needs references to `DotNetGE.Core`, to `DotNetGE.Platform.Headless`, and to `DotNetGE.Core.Generators` as an analyzer (`OutputItemType="Analyzer" ReferenceOutputAssembly="false"`). `GeneratedComponents` and `GeneratedSystems` appear in the assembly's root namespace.

### Services, Resources and Events

A System can take what is not an Entity's data by injection, and the generator turns each parameter into declared access that the scheduler orders like a Component read or write ([ADR 0034](../adr/0034-systems-take-services-resources-and-events-by-injection-with-declared-access-and-events-are-dropped-at-the-end-of-the-next-frame.md)).

A **Service** is a class or interface marked `[Service]` (`DotNetGE.Hosting`): the Time, Platform, Input, Assets, Audio, Graphics, GUI and Debug UI Services all are. A System takes `in S` to share it with other readers or `ref S` to use it alone, and the nullable `in S?` or `ref S?` when the Game may not have registered it (a Server has no Audio Service). A Service parameter with neither `in` nor `ref` is `DNGECO011`, and a class that is not marked `[Service]` is `DNGECO020`. A Service is fetched every time the System runs, so `Game.Services.Replace` can swap one while the Game runs.

A **Resource** is an unmanaged `[Resource]` struct, one value per World, created on first use. `in R` reads it and `ref R` writes it, and two Systems conflict on it by its stable id exactly as they would on a Component column. `World.GetResource<T>`, `SetResource<T>`, `HasResource<T>` and `RemoveResource<T>` are the same value for code that is not a System. An **Event** is an unmanaged `[Event]` struct. `EventWriter<E>` sends and `EventReader<E>` is enumerated (it also has `Count` and an indexer). Two senders of one Event type conflict, so the events come out in serial System order, as do a sender and a reader; two readers do not.

```csharp
[Resource]
public partial struct Score { public int Points; }

[Event]
public partial struct Coin { public int Value; }

public static class Rules
{
    [System(Phase.FixedUpdate)]
    public static void Pay(in Hero hero, EventWriter<Coin> coins)
    {
        if (hero.Collected > 0) { coins.Send(new Coin { Value = 1 }); }
    }

    [System(Phase.FixedUpdate)]
    public static void Tally(EventReader<Coin> coins, ref Score score)
    {
        foreach (var coin in coins) { score.Points += coin.Value; }
    }
}
```

An Event is readable from when it is sent until the end of the Frame after the one it was sent in, and then it is dropped (`World.EndEventFrame`, called by the Game after the Render Phase). Each reader System sees each Event once, however many times it runs in that window, because it keeps its own cursor per Event type. A System that runs before the sender in the schedule therefore sees the Event in the next Frame, not never.

Misuse is a diagnostic: `DNGECO021` (the same Service, Resource or Event taken twice, or both `in` and `ref`), `DNGECO022` (a Resource or Event that is not unmanaged) and `DNGECO023` (one that is not a partial, non-generic, accessible struct). A Prediction Set System that writes a Resource is `DNGECO025` when the Schedule is built, because a re-run could not rewind it; Events sent during a re-run are discarded.

The Input Service's Action State is a Resource of its World. A System takes it as `in ActionStates` (read) or `ref ActionStates` (write the requests that push and pop Action Maps), reached through the generated Actions' handles, and it is in Snapshots and in the World hash like any Resource.

Not everything that touches a Service is a generated System yet. A System that reads a Service and also needs a host's fields (an Entity the host created, a callback into the platform) or that is built by a factory is still a `SystemDescriptor` whose body closes over them, and a game's host class passes those alongside `GeneratedSystems.All`. `CrateDashHost` does this for its input hook, HUD and control Systems, while its audio cues are the generated `CrateCues.Detect` and `CrateCues.Play`:

```csharp
var systems = new List<SystemDescriptor>(GeneratedSystems.All)
{
    // (excerpt: the sample has four of these)
    new("CrateDash.Host.Control", Phase.FixedUpdate, (world, _) => Control(world), isExclusive: true, before: ["CrateRules.Drive"]),
    new("CrateDash.Host.Hud", Phase.Update, (world, _) => UpdateHud(world), isExclusive: true),
};
systems.AddRange(Gui.Systems());
Game = new Game(systems, gameOptions);
```

Each Renderer, the GUI, the physics step and the network endpoints still publish their Systems as hand-written descriptors (`SpriteSystems.Create`, `Gui.Systems()`, `PhysicsSystems2D.Step`, `server.Systems`); they run as Exclusive Systems, and converting them would change how much of a Frame may run in parallel.

## Command Buffers

A **Command Buffer** records Entity creations, destructions and Component changes and spawns, and the World applies it at a safe point instead of immediately. A System that declares a `CommandBuffer` parameter gets its own; the scheduler applies the buffers at sync points, in serial System order, so the result does not depend on which System ran first on which thread.

`commands.Create()` returns a deferred Entity you can use in later `Add` calls of the same buffer. Other calls are `Add<T>(entity, value)`, `Add<T>(entity)` (a Tag), `Remove<T>`, `Destroy`, `Spawn(scene)` and `Resolve(deferred)`, and `World.Apply(buffer)` applies one by hand. Crate Dash's `Spawn` System drops a crate with a Command Buffer, and `Expire` destroys it with one.

## Scheduling and determinism

The `Schedule` orders each Phase and runs it (`Schedule.Run(phase, world, executor)`):

1. **Constraints.** `[Before("name")]` and `[After("name")]` name a System or a **System Set**; `[InSet("name")]` puts a System in a Set. Ties break by registration order. A constraint that names nothing is the warning `DNGECO016`, a cycle is `DNGECO017`, a constraint that reaches only another Phase is `DNGECO018`, and two Systems with one full name are `DNGECO019`. At run time a bad schedule throws `ScheduleException` with the same codes.
2. **Derived dependencies.** The scheduler adds an edge wherever two Systems' declared access conflicts (one writes what the other reads or writes) or where a System with a Query follows a Command Buffer that may change which Entities match.
3. **Batches.** Systems with no dependency between them form a batch that an executor may run in parallel. Command Buffers are applied between batches in serial System order.

An executor (`ISystemExecutor`) runs the batches. `SerialExecutor` is the reference and the one the browser uses, because the browser runs single-threaded. `ParallelExecutor` runs independent Systems at once and must give the serial result. `SystemExecutors.Default` is the parallel one where the platform supports it, and `GameOptions.Executor` overrides it. The contract is that a System behaves as if every System ran serially in schedule order. The Equivalence Harness and the Case suites check that the parallel result matches the serial one, so a game can rely on it.

A game's own determinism is its own responsibility beyond that: Crate Dash seeds its crate generator from a `Spawner` Component so the same Recording gives the same World every time. See [Build and test](build-and-test.md#recordings-and-the-equivalence-harness).

## Change Versions and Prediction Sets

The World counts versions in serial System order (`World.ChangeVersion`). A chunk stamps a Component column with the current version when a System that may write it runs, so a System can ask what changed since an earlier version: `[Changed<T>]`, or `chunk.Changed<T>(SystemContext.LastRunVersion)` in hand-written code. `World.TryGetTickVersion` maps a Fixed Update count to a version.

A **Prediction Set** is a System Set a Client marks for Prediction. `Schedule` takes the names, and a `PredictionRunner` re-runs the set over a `RewindRing` after each correction from the Server. During a re-run, write Queries are narrowed to Entities carrying the `Predicted` Tag, Command Buffers are discarded, and `SystemContext.IsReRun` is true. Physics registers its step as a System Set (`Physics2D.Step`, `Physics3D.Step`) that declares writes to its pose and body Components, so a re-run rewinds them. See [Net](services.md#net).

## Snapshots

`World.TakeSnapshot()` captures the Entity slots, every archetype's chunk bytes, the Text Store, the Resources and the in-flight Events, slot for slot. `World.Restore(snapshot, components)` rebuilds a World that continues exactly as the captured one would; `Game.RestoreWorld` does it for the default World before the first Frame. A Snapshot is a session-local byte format, independent of the Game Module that produced it, and not a save format. The Snapshot is what the dev launcher uses to Reload a Game Module ([ADR 0004](../adr/0004-hot-reload-is-whole-module-reload-with-snapshot-restore.md)): it captures the World, rewrites it for the new build's Component layouts (`SnapshotMigrator`), and builds a new World from it.

State that is derived rather than authoritative is rebuilt, never stored: the physics Scene, the animation Pose and the Glyph Atlases are not in a Snapshot. Cosmetic state (Voices, Particles) is not either. Resources, the Events still in flight and the Input Action State are authoritative and are in a Snapshot, in a trailing section that is written only when the World has any, so a World without them keeps the bytes and hash it always had.

## Text Store

Managed text lives in a World-owned **Text Store** of immutable values (a string plus plain-data Spans), addressed by 64-bit generational `TextHandle`s that Components hold. Nothing is freed explicitly. The Game sweeps a World at the end of a Frame once enough allocations have happened (`TextStore.IsSweepDue`, a count of allocations and never time): `World.SweepText` marks every handle found in Component columns and in pending Command Buffers, frees the rest, and bumps their generations so a stale handle is detected. A `TextHandle` held by a Resource or by an Event still in flight is a root too, so the text it points at is kept.

## Scenes

A **Scene** is a stored, reusable set of Entities and Components that can be spawned into a World; there is no runtime Scene object and no prefab concept. A Scene is written as JSON with comments (`SceneText`) or built in C# (`SceneBuilder`) and baked against the generated Component descriptors (`SceneBaker`). A baked Scene decodes through the Asset Service as an Asset of kind `scene`, and a spawn is `commands.Spawn(scene)`, which returns the root Entity of the **Scene Instance**. Bake problems are stable `DNGESC` diagnostics, and a baked Scene refuses to load if a Component it uses was removed or changed layout. Destroying the root destroys the instance.

## The Transform family

`LocalTransform` (position, rotation, scale), `WorldTransform` (a matrix), `PreviousWorldTransform` and the `Interpolated` Tag are the one 3D-capable Transform that 2D and 3D Entities share ([ADR 0011](../adr/0011-one-3d-capable-transform-family-serves-2d-and-3d.md)). `ParentLink` makes an Entity's Transform relative to a parent. The Systems that resolve them are opt-in: a Game adds `TransformSystems.Create()` to its Systems, and gameplay that moves Entities in a Fixed Update orders itself `After(TransformSystems.CaptureSet)` and `Before(TransformSystems.PropagateSet)`. The Renderers read these Components and blend `Interpolated` Entities between their last two Fixed Updates by the Interpolation Alpha.

The physics packages do not write the Transform family yet. They write `Pose2D` and `Pose3D`, and a game that draws physics Entities keeps a drawable Component in step with the pose, as Crate Dash does with `Visual` in its `Mirror` System.

## Recordings

A **Recording** is an append-only byte stream: a start state (seed, Fixed Update step, catch-up cap, optionally a Snapshot), every Frame Request and Input Batch, optionally the Platform Commands the Game answered with, and World-hash checkpoints (FNV-1a 64 over each World's Snapshot bytes). The recorder is a development tool: it is compiled only where `DOTNETGE_RECORDER` is defined, which is every configuration except Release, so a packed package has none. Replay lives in `DotNetGE.Platform.Headless` (`RecordingReplayer.Replay`) and stops at the first mismatch. See [Build and test](build-and-test.md#recordings-and-the-equivalence-harness).
