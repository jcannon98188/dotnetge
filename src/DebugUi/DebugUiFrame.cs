#if DOTNETGE_DEBUGUI
using System;
using System.Collections.Generic;
using DotNetGE.Ecs;

namespace DotNetGE.DebugUi;

/// <summary>What a row of a panel is.</summary>
internal enum DebugUiRowKind : byte
{
    Label,
    Section,
    Button,
    Graph,
}

/// <summary>One row a panel asked for in a frame.</summary>
internal readonly record struct DebugUiRow(DebugUiRowKind Kind, string Text, string Key, bool Highlighted, float[]? Values, float Max);

/// <summary>
/// What a panel draws into, once per Frame (ADR 0012): the immediate-mode surface. A panel's draw callback says what it wants to show this Frame, top to bottom, and the service lays the rows out in the
/// panel's window and draws them; nothing is kept between Frames but the window's position and whether it is collapsed, so a panel always shows what it reads now.
/// </summary>
[UnstableApi]
public sealed class DebugUiFrame
{
    private readonly DebugUiService _service;
    private readonly List<DebugUiRow> _rows = [];
    private string _panelId = string.Empty;
    private World? _world;

    internal DebugUiFrame(DebugUiService service)
    {
        _service = service;
    }

    /// <summary>The World the panel inspects: the one the GUI Renderer's System was run with this Frame.</summary>
    public World World => _world ?? throw new InvalidOperationException("A panel may only be used while the Debug UI is drawing it.");

    /// <summary>The Debug UI service that draws the panel.</summary>
    public DebugUiService Service => _service;

    internal IReadOnlyList<DebugUiRow> Rows => _rows;

    /// <summary>A line of text.</summary>
    /// <param name="text">The text; it is clipped at the window's edge.</param>
    public void Label(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _rows.Add(new DebugUiRow(DebugUiRowKind.Label, text, string.Empty, false, null, 0f));
    }

    /// <summary>A line of text that heads the rows below it.</summary>
    /// <param name="title">The heading.</param>
    public void Section(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        _rows.Add(new DebugUiRow(DebugUiRowKind.Section, title, string.Empty, false, null, 0f));
    }

    /// <summary>A button that is the width of the window. It answers true in the Frame after it was pressed, once per press.</summary>
    /// <param name="id">Names the button within its panel; it must not change from Frame to Frame.</param>
    /// <param name="text">The label.</param>
    /// <param name="highlighted">True to draw the button as the selected one of a list.</param>
    /// <returns>True when the button was pressed since the last Frame.</returns>
    public bool Button(string id, string text, bool highlighted = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentNullException.ThrowIfNull(text);
        var key = _panelId + "/" + id;
        _rows.Add(new DebugUiRow(DebugUiRowKind.Button, text, key, highlighted, null, 0f));
        return _service.TakePress(key);
    }

    /// <summary>A bar graph, one bar per value, oldest at the left, in a box 40 logical units high.</summary>
    /// <param name="values">The values to show, copied.</param>
    /// <param name="max">The value a full-height bar stands for; a larger value is drawn at full height.</param>
    public void Graph(ReadOnlySpan<float> values, float max)
    {
        if (max <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(max), "The maximum of a graph must be above zero.");
        }

        _rows.Add(new DebugUiRow(DebugUiRowKind.Graph, string.Empty, string.Empty, false, values.ToArray(), max));
    }

    internal void Begin(World world, string panelId)
    {
        _world = world;
        _panelId = panelId;
        _rows.Clear();
    }

    internal void End() => _world = null;
}
#endif
