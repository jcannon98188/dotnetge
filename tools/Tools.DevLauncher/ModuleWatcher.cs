using System;
using System.IO;

namespace DotNetGE.Tools.DevLauncher;

/// <summary>
/// Watches the built Game Module and says when a new build has landed. A build writes the file in several steps, so a change counts as a new build only after the file has been
/// quiet for <c>settle</c>; the launcher then reloads at its next Frame boundary. It never reads the module itself: it only tells the loop that it is time to try.
/// </summary>
public sealed class ModuleWatcher : IDisposable
{
    private readonly FileSystemWatcher _watcher;
    private readonly TimeSpan _settle;
    private readonly object _gate = new();
    private DateTime _lastChange;
    private bool _pending;

    /// <summary>Starts watching <paramref name="modulePath"/>.</summary>
    /// <param name="modulePath">The built module assembly.</param>
    /// <param name="settle">How long the file must stay unchanged before the change is reported.</param>
    public ModuleWatcher(string modulePath, TimeSpan settle)
    {
        var full = Path.GetFullPath(modulePath);
        _settle = settle;
        _watcher = new FileSystemWatcher(Path.GetDirectoryName(full) ?? ".", Path.GetFileName(full))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
        };
        _watcher.Changed += OnChange;
        _watcher.Created += OnChange;
        _watcher.Renamed += OnChange;
        _watcher.EnableRaisingEvents = true;
    }

    /// <summary>True once, when the module changed and then stayed quiet for the settle time; the next change makes it true again.</summary>
    public bool TakeChange()
    {
        lock (_gate)
        {
            if (_pending && DateTime.UtcNow - _lastChange >= _settle)
            {
                _pending = false;
                return true;
            }

            return false;
        }
    }

    /// <summary>Stops watching.</summary>
    public void Dispose()
    {
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
    }

    private void OnChange(object sender, FileSystemEventArgs args)
    {
        lock (_gate)
        {
            _pending = true;
            _lastChange = DateTime.UtcNow;
        }
    }
}
