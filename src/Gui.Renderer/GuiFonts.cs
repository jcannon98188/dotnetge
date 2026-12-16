using System;
using System.Collections.Generic;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Layout;

namespace DotNetGE.Gui.Renderer;

/// <summary>
/// The fonts a <see cref="GuiRenderer"/> draws text with, by the id a <see cref="GuiStyle.Font"/> names. The text stack's font types are internal until the text API is designed (ADR 0015), so a
/// Game hands over the bytes of a TrueType or OpenType file and the renderer parses them. A style whose font id is not in the set uses the first font added.
/// </summary>
[UnstableApi]
public sealed class GuiFonts
{
    private readonly Dictionary<ulong, FontFace> _faces = [];
    private FontFace? _first;

    /// <summary>The number of fonts in the set.</summary>
    public int Count => _faces.Count;

    /// <summary>Adds the font in <paramref name="data"/> under <paramref name="id"/>, replacing one with that id.</summary>
    /// <param name="id">The id <see cref="GuiStyle.Font"/> names.</param>
    /// <param name="data">The bytes of an OpenType or TrueType font file.</param>
    public void Add(ulong id, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var face = FontFace.Parse(data);
        _first ??= face;
        _faces[id] = face;
    }

    /// <summary>The font under <paramref name="id"/>, or the first font added; null when the set is empty.</summary>
    internal FontFace? Find(ulong id) => _faces.TryGetValue(id, out var face) ? face : _first;

    internal sealed class Provider(GuiFonts fonts) : IFontProvider
    {
        public FontFace? GetFont(ulong font) => fonts.Find(font);
    }
}
