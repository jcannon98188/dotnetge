using System;
using System.Collections.Generic;
using DotNetGE.Assets;

namespace DotNetGE.Platform.Headless;

/// <summary>One read a <see cref="MemoryContentArea"/> was asked for, for tests that check what was and was not read.</summary>
[UnstableApi]
public readonly struct ContentReadRecord
{
    internal ContentReadRecord(string name, long offset, int length)
    {
        Name = name;
        Offset = offset;
        Length = length;
    }

    /// <summary>The file read.</summary>
    public string Name { get; }

    /// <summary>The first byte asked for.</summary>
    public long Offset { get; }

    /// <summary>The number of bytes asked for, or a negative number for the rest of the file.</summary>
    public int Length { get; }
}

/// <summary>
/// A Content Area held in memory (ADR 0016, ADR 0017): the virtual content a headless Game, a test or a server runs against, with no files involved.
/// It answers like a slow disk or a network would, deterministically: a read finishes after a chosen number of polls, so a run depends only on how
/// often the Game pumps and not on a clock. It also records every read and can be told to fail some, for tests of the loader.
/// </summary>
[UnstableApi]
public sealed class MemoryContentArea : IContentArea
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failAfterHead = new(StringComparer.Ordinal);
    private readonly List<ContentReadRecord> _reads = [];
    private readonly int _latencyPolls;

    /// <summary>Creates an empty area whose reads each stay pending for <paramref name="latencyPolls"/> polls before they finish.</summary>
    public MemoryContentArea(int latencyPolls = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(latencyPolls);
        _latencyPolls = latencyPolls;
    }

    /// <summary>Every read asked for so far, in order.</summary>
    public IReadOnlyList<ContentReadRecord> Reads => _reads;

    /// <summary>Adds or replaces a file.</summary>
    public void Add(string name, byte[] data)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(data);
        _files[name] = data;
    }

    /// <summary>Makes every read of <paramref name="name"/> that does not start at its first byte fail, as a disk that goes bad after the header was read.</summary>
    public void FailReadsAfterIndex(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _failAfterHead.Add(name);
    }

    /// <inheritdoc />
    public IContentRead Read(string name, long offset, int length)
    {
        ArgumentNullException.ThrowIfNull(name);
        _reads.Add(new ContentReadRecord(name, offset, length));
        if (!_files.TryGetValue(name, out var file))
        {
            return new MemoryRead(_latencyPolls, null, $"There is no file '{name}'.");
        }

        if (offset > 0 && _failAfterHead.Contains(name))
        {
            return new MemoryRead(_latencyPolls, null, $"The file '{name}' cannot be read past its start.");
        }

        var count = length < 0 ? file.Length - offset : length;
        if (offset < 0 || count < 0 || offset + count > file.Length)
        {
            return new MemoryRead(_latencyPolls, null, $"The range {offset}+{length} is outside the file '{name}' of {file.Length} bytes.");
        }

        var data = new byte[count];
        Array.Copy(file, offset, data, 0, count);
        return new MemoryRead(_latencyPolls, data, string.Empty);
    }

    private sealed class MemoryRead : IContentRead
    {
        private readonly byte[]? _data;
        private readonly string _error;
        private int _remaining;

        public MemoryRead(int latencyPolls, byte[]? data, string error)
        {
            _remaining = latencyPolls;
            _data = data;
            _error = error;
        }

        public byte[] Data => _data ?? Array.Empty<byte>();

        public string Error => _error;

        public ContentReadStatus Poll()
        {
            if (_data is null)
            {
                return ContentReadStatus.Failed;
            }

            if (_remaining > 0)
            {
                _remaining--;
                return ContentReadStatus.Pending;
            }

            return ContentReadStatus.Complete;
        }
    }
}
