using System;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Hosting;

namespace DotNetGE.Platform.Desktop;

/// <summary>
/// Gathers the translated input of one Frame: the event records in arrival order plus the one UTF-16 text arena the Text events point into. The
/// layer keeps one between Frames and turns it into an <see cref="InputBatch"/> (which copies, because a batch is never altered once handed over).
/// </summary>
internal sealed class InputCollector
{
    private char[] _text = new char[128];
    private int _textLength;

    /// <summary>The events so far, in arrival order.</summary>
    public List<InputEvent> Events { get; } = [];

    /// <summary>Appends one event.</summary>
    public void Add(InputEvent inputEvent) => Events.Add(inputEvent);

    /// <summary>Appends a Text event for <paramref name="text"/>, which is copied into the arena after the text of the earlier events.</summary>
    public void AddText(TimeSpan timestamp, ReadOnlySpan<char> text)
    {
        EnsureTextCapacity(text.Length);
        text.CopyTo(_text.AsSpan(_textLength));
        Events.Add(new InputEvent(InputEventKind.Text, timestamp, _textLength, text.Length));
        _textLength += text.Length;
    }

    /// <summary>Appends a Text event for UTF-8 <paramref name="utf8"/> (SDL's text), decoded into the arena; the event's length is in UTF-16 units.</summary>
    public void AddTextUtf8(TimeSpan timestamp, ReadOnlySpan<byte> utf8)
    {
        EnsureTextCapacity(Encoding.UTF8.GetMaxCharCount(utf8.Length));
        var written = Encoding.UTF8.GetChars(utf8, _text.AsSpan(_textLength));
        Events.Add(new InputEvent(InputEventKind.Text, timestamp, _textLength, written));
        _textLength += written;
    }

    /// <summary>Forgets every event and all text; the arena is reused.</summary>
    public void Clear()
    {
        Events.Clear();
        _textLength = 0;
    }

    /// <summary>The events as a batch (copied) with no leading events and no data.</summary>
    public InputBatch ToBatch() => ToBatch([], []);

    /// <summary>
    /// The events as a batch (copied), preceded by <paramref name="leading"/> events (the layer's own: <c>Resumed</c> and completed Storage requests,
    /// which come first) and carrying <paramref name="data"/> as the data arena their read completions point into.
    /// </summary>
    public InputBatch ToBatch(ReadOnlySpan<InputEvent> leading, ReadOnlySpan<byte> data)
    {
        var events = new InputEvent[leading.Length + Events.Count];
        leading.CopyTo(events);
        Events.CopyTo(events, leading.Length);
        return new InputBatch(events, _text.AsSpan(0, _textLength).ToArray(), data.ToArray());
    }

    private void EnsureTextCapacity(int extra)
    {
        var needed = _textLength + extra;
        if (needed > _text.Length)
        {
            Array.Resize(ref _text, Math.Max(needed, _text.Length * 2));
        }
    }
}
