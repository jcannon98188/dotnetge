using System;
using System.Collections.Generic;
using DotNetGE.Hosting;

namespace PlatformLayerStub;

/// <summary>
/// The stand-in for the platform's file storage: two Storage Areas of named blobs. A real layer writes a temporary file beside the target and
/// renames it over the old one; here the same all-or-nothing replace is swapping the whole array.
/// </summary>
public sealed class StubDisk
{
    private readonly Dictionary<(StorageArea Area, string Name), byte[]> _files = [];
    private bool _failNext;

    /// <summary>Makes the next write fail without touching the old content.</summary>
    public void FailNextWrite() => _failNext = true;

    /// <summary>The blob as stored, or null when there is none.</summary>
    public byte[]? Read(StorageArea area, string name) => _files.TryGetValue((area, name), out var bytes) ? (byte[])bytes.Clone() : null;

    /// <summary>Replaces the blob. <paramref name="inPlace"/> is the defect: overwrite the old bytes and keep any tail.</summary>
    public StorageStatus Write(StorageArea area, string name, ReadOnlySpan<byte> data, bool inPlace)
    {
        if (_failNext)
        {
            _failNext = false;
            return StorageStatus.Failed;
        }

        if (inPlace && _files.TryGetValue((area, name), out var old))
        {
            var merged = old.Length > data.Length ? (byte[])old.Clone() : new byte[data.Length];
            data.CopyTo(merged);
            _files[(area, name)] = merged;
        }
        else
        {
            _files[(area, name)] = data.ToArray();
        }

        return StorageStatus.Ok;
    }
}
