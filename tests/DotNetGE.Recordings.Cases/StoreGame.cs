using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace DotNetGE.Recordings.Cases;

/// <summary>How many key presses the Store Game has counted, and the last key: a Resource, so it is in the World, its Snapshot and its hash (ADR 0034).</summary>
[Resource]
public partial struct PressCount
{
    public int Presses;
    public int LastKey;
}

/// <summary>A key went down: sent when the Input Batch is read, counted a System later in the same Frame.</summary>
[Event]
public partial struct KeyPressed
{
    public int Key;
}

/// <summary>
/// The generated Systems of the Store Game: one turns key presses of the Input Batch into <see cref="KeyPressed"/> Events and one counts them into the
/// <see cref="PressCount"/> Resource. Nothing but a Resource and Events carries the game's state, so a Recording of it checks them through its World-hash checkpoints.
/// </summary>
public static class PressSystems
{
    /// <summary>Sends a KeyPressed for each key that went down in this Frame's Input Batch.</summary>
    [System(Phase.Input)]
    public static void Notice(in PlatformService platform, EventWriter<KeyPressed> pressed)
    {
        foreach (var e in platform.Input.Events.Span)
        {
            if (e.Kind == InputEventKind.KeyDown)
            {
                pressed.Send(new KeyPressed { Key = e.A });
            }
        }
    }

    /// <summary>Counts the KeyPressed Events it has not seen.</summary>
    [System(Phase.Update)]
    public static void Count(EventReader<KeyPressed> pressed, ref PressCount count)
    {
        foreach (var press in pressed)
        {
            count.Presses++;
            count.LastKey = press.Key;
        }
    }
}

/// <summary>Makes the Game the Store Cases record.</summary>
public static class StoreGame
{
    /// <summary>Creates the Game. <paramref name="systems"/> defaults to every System of <see cref="PressSystems"/>.</summary>
    /// <param name="options">The Game's options.</param>
    /// <param name="onInput">Called first thing in the Input Phase of every Frame, as <see cref="TallyGame.Create"/> does; <see cref="Capture"/> notes the Frame through it.</param>
    /// <param name="systems">The Systems to run, or null for all of them.</param>
    /// <param name="preset">Whether the World starts with a count of ten and a KeyPressed already in flight, so a Recording that starts from a Snapshot has state in the stores to restore.</param>
    public static Game Create(GameOptions options, Action<PlatformService>? onInput = null, IReadOnlyList<SystemDescriptor>? systems = null, bool preset = false)
    {
        PlatformService? platform = null;
        var list = new List<SystemDescriptor>();
        if (onInput is not null)
        {
            list.Add(new SystemDescriptor("Store.Capture", Phase.Input, (_, _) => onInput(platform!), isExclusive: true));
        }

        list.AddRange(systems ?? GeneratedSystems.All);
        var game = new Game(list, options);
        platform = game.Services.Get<PlatformService>();
        if (preset)
        {
            game.World.SetResource(new PressCount { Presses = 10, LastKey = 1 });
            game.World.GetEventWriter<KeyPressed>().Send(new KeyPressed { Key = 99 });
        }

        return game;
    }
}
