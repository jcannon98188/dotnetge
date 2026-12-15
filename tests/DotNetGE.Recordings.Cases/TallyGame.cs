using System;
using System.Runtime.CompilerServices;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace DotNetGE.Recordings.Cases;

/// <summary>What the Tally Game counts, in one Entity of its default World.</summary>
[Component]
public partial struct Tally
{
    public int Frames;
    public int Ticks;
    public int Presses;
    public int Characters;
    public int StorageCompletions;
    public int Resumes;
}

/// <summary>
/// The Game the Recording Cases and the corpus use: it counts what it is shown (Frames, Fixed Updates, key presses, committed characters, Storage
/// completions, resumes) in a Tally Component and answers with Platform Commands (a window title on every key press, a Storage write on every fourth
/// Frame, Quit on Escape), so a Recording of it exercises the Input Batch, the virtual clock, the commands and the World.
/// </summary>
public static class TallyGame
{
    public const int EscapeKey = 27;

    private static readonly ConditionalWeakTable<Game, StrongBox<Entity>> Entities = new();

    /// <summary>Creates the Game. With <paramref name="spawnInStartup"/> the Tally Entity is made by a Startup System; otherwise it is made now, so a recorder sees a World that already holds it.</summary>
    /// <param name="options">The Game's options.</param>
    /// <param name="spawnInStartup">Whether a Startup System spawns the Tally Entity.</param>
    /// <param name="onInput">Called first thing in the Input Phase of every Frame with the Platform Service, which does not touch the World: <see cref="Capture"/> notes the Frame through it.</param>
    public static Game Create(GameOptions options, bool spawnInStartup, Action<PlatformService>? onInput = null)
    {
        PlatformService? platform = null;
        var tally = new StrongBox<Entity>();
        var game = new Game(
        [
            new SystemDescriptor("Tally.Startup", Phase.Startup, (world, _) =>
            {
                if (spawnInStartup)
                {
                    tally.Value = Spawn(world);
                }
            }),
            new SystemDescriptor("Tally.Input", Phase.Input, (world, _) =>
            {
                onInput?.Invoke(platform!);
                Input(world, tally.Value, platform!);
            }),
            new SystemDescriptor("Tally.Fixed", Phase.FixedUpdate, (world, _) => world.Get<Tally>(tally.Value).Ticks++),
            new SystemDescriptor("Tally.Update", Phase.Update, (world, _) => world.Get<Tally>(tally.Value).Frames++),
        ], options);
        platform = game.Services.Get<PlatformService>();
        if (!spawnInStartup)
        {
            tally.Value = Spawn(game.World);
        }

        Entities.Add(game, tally);
        return game;
    }

    /// <summary>The Tally of a Game made by <see cref="Create"/>, as it is now.</summary>
    public static Tally Read(Game game) =>
        game.World.Get<Tally>(Entities.TryGetValue(game, out var box) ? box.Value : throw new ArgumentException("Not a Tally Game.", nameof(game)));

    private static Entity Spawn(World world)
    {
        var entity = world.Create();
        world.Add(entity, new Tally());
        return entity;
    }

    private static void Input(World world, Entity tally, PlatformService platform)
    {
        ref var counts = ref world.Get<Tally>(tally);
        var input = platform.Input;
        var pressed = false;
        foreach (var e in input.Events.Span)
        {
            switch (e.Kind)
            {
                case InputEventKind.KeyDown:
                    counts.Presses++;
                    pressed = true;
                    if (e.A == EscapeKey)
                    {
                        platform.Quit();
                    }

                    break;
                case InputEventKind.Text:
                    counts.Characters += e.B;
                    break;
                case InputEventKind.StorageWriteCompleted:
                    counts.StorageCompletions++;
                    break;
                case InputEventKind.Resumed:
                    counts.Resumes++;
                    break;
            }
        }

        if (pressed)
        {
            platform.SetWindowTitle("presses " + counts.Presses);
        }

        // The Update System has not run yet in this Frame, so Frames counts the Frames before this one.
        if (counts.Frames % 4 == 3)
        {
            platform.WriteStorage(StorageArea.UserData, "tally", BitConverter.GetBytes(counts.Presses));
        }
    }
}
