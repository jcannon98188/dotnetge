using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;

namespace DotNetGE.Tools.DevLauncher;

/// <summary>How a Reload went (ADR 0004).</summary>
public sealed class ReloadResult
{
    internal ReloadResult(bool succeeded, long frame, string? error, IReadOnlyList<string> notes)
    {
        Succeeded = succeeded;
        Frame = frame;
        Error = error;
        Notes = notes;
    }

    /// <summary>True when the Game now runs the new build. When false the Game is exactly as it was and keeps running the old build.</summary>
    public bool Succeeded { get; }

    /// <summary>The Frame the Game was at when the Reload ran, which is the Frame it continues from.</summary>
    public long Frame { get; }

    /// <summary>Why the Reload did not happen; null when it did.</summary>
    public string? Error { get; }

    /// <summary>What the migration did that a developer should know about: Components that changed, fields that were dropped or followed through a rename.</summary>
    public IReadOnlyList<string> Notes { get; }
}

/// <summary>
/// Hosts a Game Module for development (ADR 0004): it builds the <see cref="Game"/> from the module's generated registries and, when <see cref="Reload"/> is called between two
/// Frames, swaps in a freshly built module. A Reload is transactional: the new module is loaded, the old World is captured and rewritten for the new Component layouts, a new
/// World and Schedule are built from it, and only when all of that has worked is anything of the running Game replaced. A Reload that fails (a build still being written, a
/// module that does not load, a Snapshot that does not fit, Systems that cannot be ordered) leaves the Game untouched, and the old build keeps running.
/// The Game keeps its clock, its Frame count and its Services across a Reload, so the next Frame is the one the old build would have run.
/// </summary>
public sealed class DevHost : IDisposable
{
    private readonly string _modulePath;
    private readonly IReadOnlyList<ComponentDescriptor> _hostComponents;
    private GameModule _module;
    private bool _disposed;

    /// <summary>Loads the module at <paramref name="modulePath"/> and creates the Game that runs it.</summary>
    /// <param name="modulePath">The built Game Module assembly.</param>
    /// <param name="options">How the Game steps time and what it hosts; its <see cref="GameOptions.Components"/> are filled in from the module when null.</param>
    /// <param name="hostComponents">Components the host or the engine adds to the Game's World besides the module's own (they are never reloaded, so they must not change).</param>
    /// <exception cref="ModuleLoadException">The module could not be loaded.</exception>
    public DevHost(string modulePath, GameOptions? options = null, IEnumerable<ComponentDescriptor>? hostComponents = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(modulePath);
        _modulePath = System.IO.Path.GetFullPath(modulePath);
        _hostComponents = hostComponents is null ? [] : [.. hostComponents];
        _module = GameModule.Load(_modulePath);
        try
        {
            options ??= new GameOptions();
            options.Components ??= AllComponents(_module);
            Game = new Game(_module.Systems, options);
        }
        catch
        {
            _module.Dispose();
            throw;
        }
    }

    /// <summary>The Game the module runs in. It is the same object across Reloads.</summary>
    public Game Game { get; }

    /// <summary>The number of Reloads that succeeded.</summary>
    public int ReloadCount { get; private set; }

    /// <summary>The name of the assembly of the build that runs now.</summary>
    public string ModuleName => _module.Name;

    /// <summary>
    /// A reference to the build that was replaced by the last successful Reload, which does not keep it alive: once it is dead the old build has been unloaded.
    /// Null before the first Reload.
    /// </summary>
    public WeakReference? ReplacedBuild { get; private set; }

    /// <summary>Reloads the module from the same path. Call it between Frames, on the thread that runs them.</summary>
    public ReloadResult Reload()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var frame = Game.Services.Get<TimeService>().FrameCount;
        var notes = new List<string>();
        GameModule? next = null;
        var built = new List<WorldReplacement>();
        try
        {
            if (Game.Worlds.Count != 1)
            {
                throw new InvalidOperationException($"The Game has {Game.Worlds.Count} Worlds; a Reload supports a Game with one World (the module's own).");
            }

            next = GameModule.Load(_modulePath);
            var current = AllComponents(next);
            foreach (var world in Game.Worlds)
            {
                var snapshot = world.TakeSnapshot();
                var migrated = SnapshotMigrator.Migrate(snapshot, AllComponents(_module), current, next.Converters, notes);
                var restored = World.Restore(migrated, current);
                try
                {
                    built.Add(new WorldReplacement(restored, new Schedule(next.Systems)));
                }
                catch
                {
                    restored.Dispose();
                    throw;
                }
            }

            // Everything that can fail has worked: from here the swap only assigns.
            Game.ReloadWorlds(built, current);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            foreach (var replacement in built)
            {
                replacement.World.Dispose();
            }

            next?.Dispose();
            return new ReloadResult(false, frame, exception.Message, notes);
        }

        var replaced = _module;
        ReplacedBuild = replaced.ContextReference;
        _module = next;
        replaced.Dispose();
        ReloadCount++;
        return new ReloadResult(true, frame, null, notes);
    }

    /// <summary>Disposes the Game and unloads the module.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Game.Dispose();
        _module.Dispose();
    }

    private List<ComponentDescriptor> AllComponents(GameModule module)
    {
        var all = new List<ComponentDescriptor>(module.Components.Count + _hostComponents.Count);
        all.AddRange(module.Components);
        all.AddRange(_hostComponents);
        return all;
    }
}
