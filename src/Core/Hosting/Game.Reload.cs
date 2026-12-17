using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Scenes;
using DotNetGE.Systems;

namespace DotNetGE.Hosting;

/// <summary>A World rebuilt from a Snapshot of an old one, with the Schedule of the new Game Module's Systems that runs it (ADR 0004).</summary>
internal readonly record struct WorldReplacement(World World, Schedule Schedule);

public sealed partial class Game
{
    /// <summary>
    /// The swap of a Reload (ADR 0004), called by the dev launcher between two Frames: the Worlds and Schedules are replaced, one for one, and the old
    /// Worlds are disposed. The Game keeps everything else (the clock, the accumulated time, the Frame count, the Services, the Asset Service), so the next Frame
    /// is the one the old Game would have run. Each World keeps its place and whether its Startup Phase has run, so the Startup Phase does not run again.
    /// The caller builds the replacements first and so fails before anything here changes; this method only checks its arguments.
    /// </summary>
    /// <param name="replacements">One replacement per World, in the order of <see cref="Worlds"/>. The Worlds must be new (not any of the Game's).</param>
    /// <param name="components">The Components of the new Game Module, for the Scene catalog; null leaves the catalog alone.</param>
    internal void ReloadWorlds(IReadOnlyList<WorldReplacement> replacements, IEnumerable<ComponentDescriptor>? components)
    {
        ArgumentNullException.ThrowIfNull(replacements);
        ThrowIfDisposed();
        if (replacements.Count != _worlds.Count)
        {
            throw new ArgumentException($"A Reload replaces every World: the Game has {_worlds.Count} and {replacements.Count} were given.", nameof(replacements));
        }

        foreach (var replacement in replacements)
        {
            foreach (var existing in _worlds)
            {
                if (ReferenceEquals(existing, replacement.World))
                {
                    throw new ArgumentException("A replacement World must be a new World, not one the Game already runs.", nameof(replacements));
                }
            }
        }

        Enter();
        try
        {
            var catalog = components is not null && Scenes is not null ? new ComponentCatalog(components) : null;
            var old = new World[_worlds.Count];
            for (var i = 0; i < old.Length; i++)
            {
                var slot = _slots[i];
                var replacement = replacements[i];
                old[i] = slot.World;
                replacement.World.Services = Services;
                _worlds[i] = replacement.World;
                _slots[i] = new WorldSlot(replacement.World, replacement.Schedule) { Started = slot.Started, ShutDown = slot.ShutDown };
                if (slot.World.SceneSpawnerIfCreated is { } spawner)
                {
                    replacement.World.Scenes.Role = spawner.Role;
                    replacement.World.Scenes.NetworkIds = spawner.NetworkIds;
                }

                if (Scenes is not null)
                {
                    replacement.World.Scenes.Host = Scenes;
                }

                Input.Rebind(slot.World, replacement.World);
            }

            if (catalog is not null)
            {
                Scenes!.ReplaceCatalog(catalog);
            }

            foreach (var world in old)
            {
                world.Dispose();
            }
        }
        finally
        {
            _inFrame = false;
        }
    }
}
