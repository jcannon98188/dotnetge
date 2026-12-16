using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Shaping;

namespace DotNetGE.Text.Layout;

/// <summary>
/// The cached Text Layout Service (ADR 0015): layouts are keyed by text handle, style, width constraint and locale generation, kept in a bounded
/// least-recently-used cache, and invalidated by text edits (an edit makes a new <see cref="TextHandle"/>, so the old key simply stops being asked
/// for and <see cref="Sweep"/> drops it) and locale changes. Layouts are derived data and never enter a Snapshot.
/// </summary>
internal sealed class TextLayoutService
{
    private readonly record struct Key(ulong Handle, TextStyle Style, int WidthBits, int LocaleGeneration);

    private readonly TextStore _store;
    private readonly IFontProvider _fonts;
    private readonly int _capacity;
    private readonly Dictionary<FontFace, Shaper> _shapers = [];
    private readonly Dictionary<Key, LinkedListNode<(Key Key, TextLayout Layout)>> _index = [];
    private readonly LinkedList<(Key Key, TextLayout Layout)> _order = new();
    private int _localeGeneration;

    /// <summary>Creates a service over a world's text store and the fonts it may use.</summary>
    public TextLayoutService(TextStore store, IFontProvider fonts, int capacity = 256)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(fonts);
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _store = store;
        _fonts = fonts;
        _capacity = capacity;
    }

    /// <summary>The number of layouts held.</summary>
    public int Count => _index.Count;

    /// <summary>The number of requests answered from the cache.</summary>
    public int Hits { get; private set; }

    /// <summary>The number of requests that had to build a layout.</summary>
    public int Misses { get; private set; }

    /// <summary>The layout of a text for a style and width constraint (infinity for none), built on first request and reused after.</summary>
    public TextLayout Layout(TextHandle handle, TextStyle style, float maxWidth)
    {
        var key = new Key(handle.Value, style, BitConverter.SingleToInt32Bits(maxWidth), _localeGeneration);
        if (_index.TryGetValue(key, out var node))
        {
            Hits++;
            _order.Remove(node);
            _order.AddFirst(node);
            return node.Value.Layout;
        }

        Misses++;
        var layout = LayoutUncached(handle, style, maxWidth);
        var added = _order.AddFirst((key, layout));
        _index[key] = added;
        while (_index.Count > _capacity)
        {
            var oldest = _order.Last!;
            _order.RemoveLast();
            _index.Remove(oldest.Value.Key);
        }

        return layout;
    }

    /// <summary>Builds a layout without touching the cache: the reference the cache must always agree with.</summary>
    public TextLayout LayoutUncached(TextHandle handle, TextStyle style, float maxWidth) =>
        TextLayoutBuilder.Build(_store.Get(handle), style, maxWidth, _fonts, _shapers);

    /// <summary>Drops every layout of a handle.</summary>
    public void Invalidate(TextHandle handle)
    {
        var doomed = new List<Key>();
        foreach (var key in _index.Keys)
        {
            if (key.Handle == handle.Value)
            {
                doomed.Add(key);
            }
        }

        foreach (var key in doomed)
        {
            Remove(key);
        }
    }

    /// <summary>A locale change makes every held layout stale: line breaking and shaping depend on it.</summary>
    public void NotifyLocaleChanged()
    {
        _localeGeneration++;
        _index.Clear();
        _order.Clear();
    }

    /// <summary>Drops the layouts of handles the store no longer holds (edited or destroyed text).</summary>
    public void Sweep()
    {
        var doomed = new List<Key>();
        foreach (var key in _index.Keys)
        {
            if (!_store.IsValid(new TextHandle(key.Handle)))
            {
                doomed.Add(key);
            }
        }

        foreach (var key in doomed)
        {
            Remove(key);
        }
    }

    private void Remove(Key key)
    {
        if (_index.Remove(key, out var node))
        {
            _order.Remove(node);
        }
    }
}
