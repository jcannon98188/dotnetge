using System;
using System.Collections.Generic;
using System.Threading;
using DotNetGE.Assets;

namespace DotNetGE.Tools.DevLauncher;

/// <summary>
/// The Content Area of a Game run by the dev launcher (ADR 0004, ADR 0017): the files of the latest successful bake, held in memory, replaced as one set when the content is baked again.
/// A read copies its bytes at the moment it is asked for and completes at once, so a read already started keeps the bytes of the bake it was started against and the files of two
/// bakes never mix inside one read. The Asset Service is told to look at the new files by <c>AssetService.Reload</c>, which the content reloader calls right after <see cref="Replace"/>.
/// </summary>
public sealed class ReloadableContentArea : IContentArea
{
    private IReadOnlyDictionary<string, byte[]> _files = new Dictionary<string, byte[]>(StringComparer.Ordinal);

    /// <summary>Makes <paramref name="files"/> the content the area serves, from the next read on.</summary>
    public void Replace(IReadOnlyDictionary<string, byte[]> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        Volatile.Write(ref _files, files);
    }

    /// <inheritdoc />
    public IContentRead Read(string name, long offset, int length)
    {
        ArgumentNullException.ThrowIfNull(name);
        var files = Volatile.Read(ref _files);
        if (!files.TryGetValue(name, out var file))
        {
            return new ImmediateRead(null, $"There is no file '{name}'.");
        }

        if (offset < 0 || offset > file.Length || length < -1)
        {
            return new ImmediateRead(null, $"The range {offset}+{length} is not a range of the file '{name}'.");
        }

        var count = length < 0 ? file.Length - (int)offset : length;
        if (offset + count > file.Length)
        {
            return new ImmediateRead(null, $"The range {offset}+{length} is past the end of the file '{name}'.");
        }

        var data = new byte[count];
        Array.Copy(file, (int)offset, data, 0, count);
        return new ImmediateRead(data, string.Empty);
    }

    private sealed class ImmediateRead : IContentRead
    {
        private readonly byte[]? _data;
        private readonly string _error;

        public ImmediateRead(byte[]? data, string error)
        {
            _data = data;
            _error = error;
        }

        public byte[] Data => _data ?? [];

        public string Error => _error;

        public ContentReadStatus Poll() => _data is null ? ContentReadStatus.Failed : ContentReadStatus.Complete;
    }
}
