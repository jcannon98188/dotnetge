using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Localisation;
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
    // A layout is keyed by a stored text's handle or, for text resolved from a String Table key, by the resolved value itself (Handle is 0 then).
    private readonly record struct Key(ulong Handle, TextValue? Resolved, TextStyle Style, int WidthBits, int LocaleGeneration);

    private readonly TextStore _store;
    private readonly IFontProvider _fonts;
    private readonly int _capacity;
    private readonly Dictionary<FontFace, Shaper> _shapers = [];
    private readonly Dictionary<Key, LinkedListNode<(Key Key, TextLayout Layout)>> _index = [];
    private readonly LinkedList<(Key Key, TextLayout Layout)> _order = new();
    private int _localeGeneration;
    private int _observedLocale;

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
        var key = new Key(handle.Value, null, style, BitConverter.SingleToInt32Bits(maxWidth), _localeGeneration);
        return TryHit(key, out var cached) ? cached : Add(key, LayoutUncached(handle, style, maxWidth));
    }

    /// <summary>
    /// The layout of a text value that no World stores, such as the literal text of a Debug UI draw command: it is cached by the value itself, like a resolved localised text, so the same
    /// words laid out every frame are built once.
    /// </summary>
    public TextLayout Layout(TextValue value, TextStyle style, float maxWidth)
    {
        ArgumentNullException.ThrowIfNull(value);
        var key = new Key(0, value, style, BitConverter.SingleToInt32Bits(maxWidth), _localeGeneration);
        return TryHit(key, out var cached) ? cached : Add(key, TextLayoutBuilder.Build(value, style, maxWidth, _fonts, _shapers));
    }

    /// <summary>
    /// The layout of a localised reference (ADR 0024): <paramref name="key"/> is resolved in the locale service's current locale at layout time, so a locale change
    /// shows in the next layout with nothing else to notify. The service drops every held layout the first time it sees a new locale generation.
    /// </summary>
    public TextLayout Layout(LocaleService locale, StringKey key, IReadOnlyDictionary<string, object?>? arguments, TextStyle style, float maxWidth)
    {
        ArgumentNullException.ThrowIfNull(locale);
        if (locale.Generation != _observedLocale)
        {
            _observedLocale = locale.Generation;
            NotifyLocaleChanged();
        }

        var value = locale.Resolve(key, arguments);
        var cacheKey = new Key(0, value, style, BitConverter.SingleToInt32Bits(maxWidth), _localeGeneration);
        return TryHit(cacheKey, out var cached) ? cached : Add(cacheKey, TextLayoutBuilder.Build(value, style, maxWidth, _fonts, _shapers));
    }

    private bool TryHit(Key key, out TextLayout layout)
    {
        if (_index.TryGetValue(key, out var node))
        {
            Hits++;
            _order.Remove(node);
            _order.AddFirst(node);
            layout = node.Value.Layout;
            return true;
        }

        layout = null!;
        return false;
    }

    private TextLayout Add(Key key, TextLayout layout)
    {
        Misses++;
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
            if (key.Resolved is null && !_store.IsValid(new TextHandle(key.Handle)))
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
