using System;
using System.Collections.Generic;

namespace DotNetGE.Hosting;

/// <summary>
/// The Game's side of the Platform Layer seam, registered as a Service (ADR 0016). Systems read the current <see cref="Request"/> and
/// <see cref="Input"/> from it and issue Platform Commands through it; the layer drains the recorded commands after each Frame. Commands are
/// requests, never calls into the platform from a System, so a Game behaves the same on every layer.
/// </summary>
[UnstableApi]
[Service]
public sealed class PlatformService
{
    private readonly List<PlatformCommand> _commands = [];
    private int _lastStorageId;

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

    /// <summary>
    /// Asks the layer to store <paramref name="data"/> as the blob <paramref name="name"/> in <paramref name="area"/>, replacing any earlier blob of that
    /// name as one atomic step: afterwards a reader finds the old content or the new, never a mixture, and a failed write leaves the old content. The
    /// bytes are copied now. The layer reports the outcome as a <see cref="InputEventKind.StorageWriteCompleted"/> event in a later Input Batch.
    /// </summary>
    /// <returns>The id of the write, which that event carries.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or contains a path separator: names are path-free.</exception>
    public int WriteStorage(StorageArea area, string name, ReadOnlySpan<byte> data)
    {
        CheckStorageName(name);
        var id = ++_lastStorageId;
        _commands.Add(new PlatformCommand(PlatformCommandKind.StorageWrite, name, area, id, data.ToArray()));
        return id;
    }

    /// <summary>
    /// Asks the layer to read the blob <paramref name="name"/> of <paramref name="area"/>. The layer reports it as a
    /// <see cref="InputEventKind.StorageReadCompleted"/> event in a later Input Batch, with the bytes in the batch's data arena.
    /// </summary>
    /// <returns>The id of the read, which that event carries.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or contains a path separator.</exception>
    public int ReadStorage(StorageArea area, string name)
    {
        CheckStorageName(name);
        var id = ++_lastStorageId;
        _commands.Add(new PlatformCommand(PlatformCommandKind.StorageRead, name, area, id));
        return id;
    }

    /// <summary>The commands issued since the last drain, in order, without draining them (the recorder reads them at the end of a Frame).</summary>
    internal IReadOnlyList<PlatformCommand> Pending => _commands;

    /// <summary>Records a command issued by an engine Service (the Input Service's rumble and pointer lock requests).</summary>
    internal void Issue(in PlatformCommand command) => _commands.Add(command);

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

    private static void CheckStorageName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0 || name.Contains('/') || name.Contains('\\') || name is "." or "..")
        {
            throw new ArgumentException("A Storage name is a plain key: not empty, no path separators, not '.' or '..'.", nameof(name));
        }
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
        Area = StorageArea.UserData;
        Id = 0;
        Data = default;
    }

    /// <summary>Creates a Storage command: <paramref name="text"/> is the blob's name, <paramref name="id"/> the id its completion event carries.</summary>
    public PlatformCommand(PlatformCommandKind kind, string? text, StorageArea area, int id, ReadOnlyMemory<byte> data = default)
    {
        Kind = kind;
        Text = text;
        Area = area;
        Id = id;
        Data = data;
    }

    /// <summary>What is asked.</summary>
    public PlatformCommandKind Kind { get; }

    /// <summary>The string payload of the kind (the blob name of a Storage command), or null when the kind has none.</summary>
    public string? Text { get; }

    /// <summary>The Storage Area of a Storage command.</summary>
    public StorageArea Area { get; }

    /// <summary>The id of a Storage command, which its completion event carries back; zero for other kinds.</summary>
    public int Id { get; }

    /// <summary>The bytes of a <see cref="PlatformCommandKind.StorageWrite"/>; empty for other kinds.</summary>
    public ReadOnlyMemory<byte> Data { get; }
}

/// <summary>The kinds of <see cref="PlatformCommand"/>. Append-only.</summary>
[UnstableApi]
public enum PlatformCommandKind
{
    /// <summary>End the application.</summary>
    Quit = 0,

    /// <summary>Set the window title to <see cref="PlatformCommand.Text"/>.</summary>
    SetWindowTitle = 1,

    /// <summary>Store <see cref="PlatformCommand.Data"/> as the blob named <see cref="PlatformCommand.Text"/> in <see cref="PlatformCommand.Area"/>, replacing it atomically; answered by <see cref="InputEventKind.StorageWriteCompleted"/>.</summary>
    StorageWrite = 2,

    /// <summary>Read the blob named <see cref="PlatformCommand.Text"/> from <see cref="PlatformCommand.Area"/>; answered by <see cref="InputEventKind.StorageReadCompleted"/>.</summary>
    StorageRead = 3,

    /// <summary>Rumble a gamepad. <see cref="PlatformCommand.Id"/> is the gamepad's id and <see cref="PlatformCommand.Data"/> is eight bytes, little-endian: the low-frequency motor (u16, 0 to 65535), the high-frequency motor (u16) and the duration in milliseconds (u32). A layer that cannot rumble ignores it; rumble is cosmetic.</summary>
    Rumble = 4,

    /// <summary>Lock or release the pointer. <see cref="PlatformCommand.Id"/> is 1 to lock (hide the cursor, report relative motion) and 0 to release. The layer answers with <see cref="InputEventKind.PointerLockChanged"/>.</summary>
    PointerLock = 5,
}
