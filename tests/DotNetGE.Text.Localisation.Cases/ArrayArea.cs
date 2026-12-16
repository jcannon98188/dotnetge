using System;
using System.Collections.Generic;
using DotNetGE.Assets;

namespace DotNetGE.Text.Localisation.Cases;

/// <summary>A Content Area over byte arrays, complete the moment it is read: what the text asset Cases mount a baked pack on.</summary>
internal sealed class ArrayArea : IContentArea
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public void Add(string name, byte[] data) => _files[name] = data;

    public IContentRead Read(string name, long offset, int length)
    {
        if (!_files.TryGetValue(name, out var file))
        {
            return new Done(null, "There is no file '" + name + "'.");
        }

        var count = length < 0 ? file.Length - (int)offset : length;
        var data = new byte[count];
        Array.Copy(file, (int)offset, data, 0, count);
        return new Done(data, string.Empty);
    }

    private sealed class Done(byte[]? data, string error) : IContentRead
    {
        public byte[] Data { get; } = data ?? [];

        public string Error { get; } = error;

        public ContentReadStatus Poll() => data is null ? ContentReadStatus.Failed : ContentReadStatus.Complete;
    }
}
