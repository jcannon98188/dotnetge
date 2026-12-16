using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Content.Build;

namespace DotNetGE.Content.Cases;

/// <summary>A content folder in memory, for the atlas importer's reads. The Graphics Cases compile this file in too, to bake atlases for their loader Cases.</summary>
internal sealed class MemoryFiles : ISourceFiles
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public MemoryFiles Add(string path, byte[] bytes)
    {
        _files[path] = bytes;
        return this;
    }

    public MemoryFiles AddPng(string path, int width, int height, int salt) => Add(path, PngWriter.FromRgba(Pixels(width, height, salt), width, height));

    public MemoryFiles AddRgba(string path, int width, int height, byte[] rgba) => Add(path, PngWriter.FromRgba(rgba, width, height));

    public static byte[] Pixels(int width, int height, int salt)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = ((y * width) + x) * 4;
                pixels[i] = (byte)((x * 9) + salt);
                pixels[i + 1] = (byte)((y * 13) + salt);
                pixels[i + 2] = (byte)(salt * 5);
                pixels[i + 3] = 255;
            }
        }

        return pixels;
    }

    public byte[]? Read(string path) => _files.TryGetValue(path, out var bytes) ? bytes : null;

    public IReadOnlyList<string> List(string folder) => _files.Keys.Where(p => p.StartsWith(folder, StringComparison.Ordinal)).OrderBy(p => p, StringComparer.Ordinal).ToArray();
}
