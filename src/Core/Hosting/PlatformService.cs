using System;
using System.Collections.Generic;

namespace DotNetGE.Hosting;

/// <summary>
/// The Game's side of the Platform Layer seam, registered as a Service (ADR 0016). Systems read the current <see cref="Request"/> and
/// <see cref="Input"/> from it and issue Platform Commands through it; the layer drains the recorded commands after each Frame. Commands are
/// requests, never calls into the platform from a System, so a Game behaves the same on every layer.
/// </summary>
[UnstableApi]
public sealed class PlatformService
{
    private readonly List<PlatformCommand> _commands = [];

    internal PlatformService()
    {
    }

    /// <summary>The Frame Request of the Frame being run (the default value before the first Frame).</summary>
    public FrameRequest Request { get; internal set; }

    /// <summary>The Input Batch of the Frame being run, valid for that Frame only.</summary>
    public InputBatch Input { get; internal set; }

    /// <summary>Asks the layer to end the application.</summary>
    public void Quit() => _commands.Add(new PlatformCommand(PlatformCommandKind.Quit));

    /// <summary>Asks the layer to set the window title (a headless layer only records it).</summary>
    public void SetWindowTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        _commands.Add(new PlatformCommand(PlatformCommandKind.SetWindowTitle, title));
    }

    /// <summary>Moves the commands recorded since the last drain, in the order issued, to the end of <paramref name="into"/> and clears them.</summary>
    /// <returns>How many commands were moved.</returns>
    public int DrainCommands(List<PlatformCommand> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        var count = _commands.Count;
        into.AddRange(_commands);
        _commands.Clear();
        return count;
    }
}

/// <summary>One request from the Game to the Platform Layer (ADR 0016).</summary>
[UnstableApi]
public readonly struct PlatformCommand
{
    /// <summary>Creates a command.</summary>
    public PlatformCommand(PlatformCommandKind kind, string? text = null)
    {
        Kind = kind;
        Text = text;
    }

    /// <summary>What is asked.</summary>
    public PlatformCommandKind Kind { get; }

    /// <summary>The string payload of the kind, or null when the kind has none.</summary>
    public string? Text { get; }
}

/// <summary>The kinds of <see cref="PlatformCommand"/>. Append-only.</summary>
[UnstableApi]
public enum PlatformCommandKind
{
    /// <summary>End the application.</summary>
    Quit = 0,

    /// <summary>Set the window title to <see cref="PlatformCommand.Text"/>.</summary>
    SetWindowTitle = 1,
}
