using System;
using System.IO;
using System.Text;
using DotNetGE.Hosting;

namespace DotNetGE.Platform.Desktop;

/// <summary>
/// The desktop Storage Areas (ADR 0033) on plain files: <c>&lt;root&gt;/user</c> for user data and <c>&lt;root&gt;/cache</c> for the cache, one file per
/// blob. A write is an atomic replace: the bytes go to a temporary file in a hidden folder of the same Storage Area, are flushed to the disk, and
/// replace the blob in one rename, so a reader (or a crash) sees the old blob or the new one and never a half-written one. A failure of any kind is
/// <see cref="StorageStatus.Failed"/> and leaves the old blob whole.
/// </summary>
internal sealed class FileStorage
{
    private const string TemporaryFolder = ".tmp";

    private static readonly string[] s_deviceNames =
    [
        "con", "prn", "aux", "nul",
        "com0", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt0", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    ];

    private readonly string _root;

    /// <summary>Creates the storage under <paramref name="root"/>. Nothing is touched on disk until the first write.</summary>
    public FileStorage(string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        _root = root;
    }

    /// <summary>When true the next <see cref="Write"/> fails without touching the disk, then the flag clears: it lets a test exercise a Game's failure path.</summary>
    public bool FailNextWrite { get; set; }

    /// <summary>The directory holding the blobs of <paramref name="area"/>.</summary>
    public string AreaDirectory(StorageArea area) => Path.Combine(_root, area == StorageArea.Cache ? "cache" : "user");

    /// <summary>The hidden directory a write stages its bytes in before the rename. It is never listed among the blobs: no blob's file name starts with a dot.</summary>
    public string TemporaryDirectory(StorageArea area) => Path.Combine(AreaDirectory(area), TemporaryFolder);

    /// <summary>The file a blob is stored in.</summary>
    public string PathOf(StorageArea area, string name) => Path.Combine(AreaDirectory(area), FileNameFor(name));

    /// <summary>Replaces the whole blob <paramref name="name"/> in <paramref name="area"/> with <paramref name="data"/>, atomically.</summary>
    public StorageStatus Write(StorageArea area, string name, ReadOnlySpan<byte> data)
    {
        if (FailNextWrite)
        {
            FailNextWrite = false;
            return StorageStatus.Failed;
        }

        try
        {
            var target = PathOf(area, name);
            var staging = TemporaryDirectory(area);
            Directory.CreateDirectory(staging);
            var temporary = Path.Combine(staging, Guid.NewGuid().ToString("N"));
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.WriteThrough))
                {
                    stream.Write(data);
                    stream.Flush(flushToDisk: true);
                }

                File.Move(temporary, target, overwrite: true);
                return StorageStatus.Ok;
            }
            catch
            {
                TryDelete(temporary);
                throw;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return StorageStatus.Failed;
        }
    }

    /// <summary>Reads the whole blob. <paramref name="data"/> is empty unless the status is <see cref="StorageStatus.Ok"/>.</summary>
    public StorageStatus Read(StorageArea area, string name, out byte[] data)
    {
        data = [];
        string path;
        try
        {
            path = PathOf(area, name);
        }
        catch (ArgumentException)
        {
            return StorageStatus.NotFound;
        }

        try
        {
            data = File.ReadAllBytes(path);
            return StorageStatus.Ok;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            data = [];
            return File.Exists(path) ? StorageStatus.Failed : StorageStatus.NotFound;
        }
    }

    /// <summary>
    /// The file name of a blob: a reversible encoding that every file system takes and that never makes two names share a file, even on a case-insensitive
    /// one. Lowercase letters, digits and <c>_ - .</c> stay as they are; an uppercase letter becomes <c>+</c> and its lowercase; every other character becomes
    /// <c>%XX</c> per UTF-8 byte (uppercase hex; a lone surrogate becomes <c>%uXXXX</c>). A leading or trailing dot is encoded (a stored file is never hidden, and
    /// Windows trims a trailing dot), and so is the first letter of a Windows device name such as <c>nul</c>.
    /// </summary>
    public static string FileNameFor(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var text = new StringBuilder(name.Length + 8);
        Span<byte> bytes = stackalloc byte[4];
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '_' or '-')
            {
                text.Append(c);
            }
            else if (c == '.')
            {
                if (i == 0 || i == name.Length - 1)
                {
                    AppendByte(text, (byte)'.');
                }
                else
                {
                    text.Append('.');
                }
            }
            else if (char.IsAsciiLetterUpper(c))
            {
                text.Append('+').Append(char.ToLowerInvariant(c));
            }
            else if (char.IsHighSurrogate(c) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]))
            {
                var count = Encoding.UTF8.GetBytes(name.AsSpan(i, 2), bytes);
                for (var b = 0; b < count; b++)
                {
                    AppendByte(text, bytes[b]);
                }

                i++;
            }
            else if (char.IsSurrogate(c))
            {
                text.Append("%u").Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
            }
            else
            {
                var count = Encoding.UTF8.GetBytes(name.AsSpan(i, 1), bytes);
                for (var b = 0; b < count; b++)
                {
                    AppendByte(text, bytes[b]);
                }
            }
        }

        var file = text.ToString();
        var firstDot = file.IndexOf('.');
        var stem = file.AsSpan(0, firstDot >= 0 ? firstDot : file.Length);
        foreach (var device in s_deviceNames)
        {
            if (stem.SequenceEqual(device))
            {
                // "nul" and "nul.txt" are the same device to Windows: encode the first letter so the name is an ordinary file.
                return "%" + ((int)file[0]).ToString("X2", System.Globalization.CultureInfo.InvariantCulture) + file[1..];
            }
        }

        return file;
    }

    private static void AppendByte(StringBuilder text, byte value) =>
        text.Append('%').Append(value.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The staged file is already unusable; the failure being reported is the write's.
        }
    }
}
