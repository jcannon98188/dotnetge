#if DOTNETGE_DEBUGUI
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Ecs;
using DotNetGE.Gui.Renderer;
using DotNetGE.Hosting;
using DotNetGE.Input;

namespace DotNetGE.DebugUi;

/// <summary>
/// The Debug UI Service (ADR 0012): an immediate-mode overlay of small windows over the Game, for the developer and compiled out of Release builds. It is not part of the GUI: it has no nodes and no Entities, and
/// keeps no state in a World. Each panel is a callback that says what it shows this Frame; the service lays the rows out in a window, and the GUI Renderer draws them in the same pass as the GUI, over it,
/// because the service is one of its <see cref="IGuiCommandSource"/>s.
/// </summary>
/// <remarks>
/// <para>
/// A window is 20 logical units of title bar, then 6 of padding, the rows (16 each; a graph 40) and 6 of padding, the text 12 points; every measure is multiplied by the display scale. The window's position and
/// width are in logical units and the service moves a window when its title bar is dragged and collapses it when the title bar is clicked.
/// </para>
/// <para>
/// Input (ADR 0031): <see cref="Attach"/> puts <see cref="Route"/> first in the Game's Input Phase. It consumes the press of the toggle key (<see cref="ToggleScancode"/>), and presses and wheel events over a window
/// (hit-tested against where the windows were drawn last Frame), so the Game never sees them nor the releases of those presses.
/// </para>
/// </remarks>
[UnstableApi]
[Service]
public sealed class DebugUiService : IGuiCommandSource
{
    private const float TitleHeight = 20f;
    private const float Padding = 6f;
    private const float RowHeight = 16f;
    private const float GraphHeight = 40f;
    private const float FontSize = 12f;
    private const float ButtonInset = 4f;
    private const float DragSlop = 3f;
    private const int MaxFrameTimes = 120;

    private static readonly Vector4 BackgroundColor = new(0.06f, 0.07f, 0.09f, 0.88f);
    private static readonly Vector4 TitleColor = new(0.17f, 0.22f, 0.32f, 0.96f);
    private static readonly Vector4 TextColor = new(0.9f, 0.92f, 0.95f, 1f);
    private static readonly Vector4 SectionColor = new(0.55f, 0.78f, 1f, 1f);
    private static readonly Vector4 ButtonColor = new(0.22f, 0.24f, 0.3f, 1f);
    private static readonly Vector4 HighlightColor = new(0.25f, 0.45f, 0.75f, 1f);
    private static readonly Vector4 GraphBackColor = new(0f, 0f, 0f, 0.5f);
    private static readonly Vector4 BarColor = new(0.35f, 0.85f, 0.45f, 1f);

    private readonly List<Panel> _panels = [];
    private readonly List<float> _frameTimes = [];
    private Game? _game;
    private InputRouter? _previousRouter;
    private TimeSpan? _lastTimestamp;
    private float _scale = 1f;
    private string? _pressed;
    private Panel? _dragging;
    private float _dragLastX;
    private float _dragLastY;
    private float _dragStartX;
    private float _dragStartY;
    private bool _dragMoved;
    private InputEvent[] _blanked = [];

    /// <summary>True while the overlay is shown. It starts hidden; <see cref="ToggleScancode"/> flips it.</summary>
    public bool Visible { get; set; }

    /// <summary>The id of the GUI Renderer's font set the overlay's text is drawn in.</summary>
    public ulong Font { get; set; }

    /// <summary>The physical key (USB HID usage) that shows and hides the overlay: 60, F3, by default. Zero for none.</summary>
    public int ToggleScancode { get; set; } = 60;

    /// <summary>The Entity the Entity browser shows the Components of, or the null Entity.</summary>
    public Entity SelectedEntity { get; set; }

    /// <summary>The Frame times <see cref="Record"/> was given, in milliseconds, oldest first; the last 120.</summary>
    public ReadOnlySpan<float> FrameTimesMs => CollectionsMarshal.AsSpan(_frameTimes);

    /// <summary>The ids of the panels, in the order they are drawn (the last is on top).</summary>
    public IReadOnlyList<string> PanelIds
    {
        get
        {
            var ids = new string[_panels.Count];
            for (var i = 0; i < ids.Length; i++)
            {
                ids[i] = _panels[i].Id;
            }

            return ids;
        }
    }

    /// <summary>Adds a panel: a window whose rows <paramref name="draw"/> says every Frame the overlay is visible and the window is not collapsed.</summary>
    /// <param name="id">Names the panel; it must be unique.</param>
    /// <param name="title">The window's title.</param>
    /// <param name="draw">Says what the panel shows this Frame.</param>
    /// <param name="x">The window's left edge in logical units.</param>
    /// <param name="y">The window's top edge in logical units.</param>
    /// <param name="width">The window's width in logical units.</param>
    public void AddPanel(string id, string title, Action<DebugUiFrame> draw, float x = 8f, float y = 8f, float width = 240f)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(width, 2f * Padding);
        foreach (var existing in _panels)
        {
            if (existing.Id == id)
            {
                throw new ArgumentException($"There is already a panel called {id}.", nameof(id));
            }
        }

        _panels.Add(new Panel(id, title, draw, x, y, width, new DebugUiFrame(this)));
    }

    /// <summary>Adds the Frame time panel, the World inspector and the Entity browser, the panels the engine ships.</summary>
    public void AddDefaultPanels()
    {
        AddPanel("frame-time", "Frame time", DebugUiPanels.FrameTime, x: 8f, y: 8f, width: 220f);
        AddPanel("world", "World", DebugUiPanels.World, x: 8f, y: 152f, width: 220f);
        AddPanel("entities", "Entities", new EntityBrowser().Draw, x: 236f, y: 8f, width: 320f);
    }

    /// <summary>True when the window of panel <paramref name="id"/> is collapsed to its title bar.</summary>
    public bool IsCollapsed(string id) => Find(id).Collapsed;

    /// <summary>Collapses the window of panel <paramref name="id"/> to its title bar, or opens it.</summary>
    public void SetCollapsed(string id, bool collapsed) => Find(id).Collapsed = collapsed;

    /// <summary>Where the window of panel <paramref name="id"/> was drawn in the last Frame, in physical pixels, or an empty rectangle when it was not drawn.</summary>
    public GuiPixelRect WindowBounds(string id) => Find(id).Bounds;

    /// <summary>Where the window of panel <paramref name="id"/> is, in logical units.</summary>
    public Vector2 WindowPosition(string id)
    {
        var panel = Find(id);
        return new Vector2(panel.X, panel.Y);
    }

    /// <summary>Notes how long a Frame took; <see cref="Attach"/> does it for every Frame, a Game that does not attach can call it itself.</summary>
    /// <param name="frameTime">The duration of the Frame.</param>
    public void Record(TimeSpan frameTime)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(frameTime, TimeSpan.Zero);
        if (_frameTimes.Count == MaxFrameTimes)
        {
            _frameTimes.RemoveAt(0);
        }

        _frameTimes.Add((float)frameTime.TotalMilliseconds);
    }

    /// <summary>Connects the service to a Game: it registers itself in the Game's Services, notes each Frame's duration, and takes the Input Service's router so that it sees the input first. A router already set (the GUI's) still runs after it, on what the overlay did not take.</summary>
    /// <param name="game">The Game. Attach the GUI Service first, so its router is the one this one runs ahead of.</param>
    public void Attach(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (_game is not null)
        {
            throw new InvalidOperationException("The DebugUiService is already attached to a Game.");
        }

        _game = game;
        _previousRouter = game.Input.GuiRouter;
        game.Services.Add(this);
        game.Input.GuiRouter = RouteAndChain;
    }

    /// <inheritdoc />
    public void Append(World world, float displayScale, List<GuiDrawCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(commands);
        _scale = displayScale > 0f ? displayScale : 1f;
        foreach (var panel in _panels)
        {
            panel.Bounds = default;
            panel.TitleBar = default;
            panel.Buttons.Clear();
        }

        if (!Visible)
        {
            return;
        }

        foreach (var panel in _panels)
        {
            DrawWindow(panel, world, _scale, commands);
        }
    }

    /// <summary>
    /// Looks at a Frame's input before the Game does (ADR 0031) and marks what the overlay takes. The toggle key is always taken (a key repeat only takes it, it does not flip the overlay); while the overlay
    /// is visible so are the presses and wheel events over a window, and the pointer's movement while a window is being dragged. A release is never marked: the Input Service hides the release of a consumed press itself.
    /// </summary>
    /// <param name="batch">The Frame's Input Batch.</param>
    /// <param name="consumption">The overlay of consumed events to mark.</param>
    public void Route(in InputBatch batch, InputConsumption consumption)
    {
        ArgumentNullException.ThrowIfNull(consumption);
        var events = batch.Events.Span;
        for (var i = 0; i < events.Length; i++)
        {
            var e = events[i];
            switch (e.Kind)
            {
                case InputEventKind.KeyDown when ToggleScancode != 0 && e.A == ToggleScancode:
                    if ((e.D & 1) == 0)
                    {
                        Visible = !Visible;
                        _dragging = null;
                    }

                    consumption.Consume(i);
                    break;
                case InputEventKind.PointerMove when Visible && _dragging is not null:
                    Drag(e.A, e.B);
                    consumption.Consume(i);
                    break;
                case InputEventKind.PointerDown when Visible:
                    if (HitWindow(e.B, e.C) is { } pressed)
                    {
                        consumption.Consume(i);
                        Press(pressed, e.A, e.B, e.C);
                    }

                    break;
                case InputEventKind.PointerUp when Visible && _dragging is not null && e.A == 0:
                    if (!_dragMoved)
                    {
                        _dragging.Collapsed = !_dragging.Collapsed;
                    }

                    _dragging = null;
                    break;
                case InputEventKind.Wheel when Visible && HitWindow(e.C, e.D) is not null:
                    consumption.Consume(i);
                    break;
            }
        }
    }

    internal bool TakePress(string key)
    {
        if (_pressed != key)
        {
            return false;
        }

        _pressed = null;
        return true;
    }

    private void RouteAndChain(in InputBatch batch, InputConsumption consumption)
    {
        var timestamp = _game!.Services.Get<PlatformService>().Request.Timestamp;
        if (_lastTimestamp is { } last && timestamp > last)
        {
            Record(timestamp - last);
        }

        _lastTimestamp = timestamp;
        Route(in batch, consumption);
        if (_previousRouter is null)
        {
            return;
        }

        var events = batch.Events.Span;
        var anyConsumed = false;
        for (var i = 0; i < events.Length; i++)
        {
            anyConsumed |= consumption.IsConsumed(i);
        }

        if (!anyConsumed)
        {
            _previousRouter(in batch, consumption);
            return;
        }

        // The router behind this one must not see what this one took: it gets the Batch with those events blanked, and the same overlay, so what it marks is marked for the Game.
        if (_blanked.Length < events.Length)
        {
            _blanked = new InputEvent[Math.Max(events.Length, _blanked.Length * 2)];
        }

        for (var i = 0; i < events.Length; i++)
        {
            _blanked[i] = consumption.IsConsumed(i) ? default : events[i];
        }

        var blank = new InputBatch(new ReadOnlyMemory<InputEvent>(_blanked, 0, events.Length), batch.TextArena, batch.DataArena);
        _previousRouter(in blank, consumption);
    }

    private Panel? HitWindow(float x, float y)
    {
        for (var i = _panels.Count - 1; i >= 0; i--)
        {
            var bounds = _panels[i].Bounds;
            if (!bounds.IsEmpty && x >= bounds.X && x < bounds.Right && y >= bounds.Y && y < bounds.Bottom)
            {
                return _panels[i];
            }
        }

        return null;
    }

    private void Press(Panel panel, int button, float x, float y)
    {
        if (button != 0)
        {
            return;
        }

        var title = panel.TitleBar;
        if (y < title.Bottom)
        {
            _dragging = panel;
            _dragLastX = _dragStartX = x;
            _dragLastY = _dragStartY = y;
            _dragMoved = false;
            return;
        }

        foreach (var (key, bounds) in panel.Buttons)
        {
            if (x >= bounds.X && x < bounds.Right && y >= bounds.Y && y < bounds.Bottom)
            {
                _pressed = key;
                return;
            }
        }
    }

    private void Drag(float x, float y)
    {
        var panel = _dragging!;
        if (Math.Abs(x - _dragStartX) > DragSlop || Math.Abs(y - _dragStartY) > DragSlop)
        {
            _dragMoved = true;
        }

        if (_dragMoved)
        {
            panel.X += (x - _dragLastX) / _scale;
            panel.Y += (y - _dragLastY) / _scale;
        }

        _dragLastX = x;
        _dragLastY = y;
    }

    private void DrawWindow(Panel panel, World world, float scale, List<GuiDrawCommand> commands)
    {
        var frame = panel.Frame;
        frame.Begin(world, panel.Id);
        try
        {
            if (!panel.Collapsed)
            {
                panel.Draw(frame);
            }
        }
        finally
        {
            frame.End();
        }

        var contentHeight = 0f;
        foreach (var row in frame.Rows)
        {
            contentHeight += row.Kind == DebugUiRowKind.Graph ? GraphHeight : RowHeight;
        }

        var height = panel.Collapsed ? TitleHeight : TitleHeight + Padding + contentHeight + Padding;
        var window = new GuiPixelRect(panel.X * scale, panel.Y * scale, panel.Width * scale, height * scale);
        var titleBar = new GuiPixelRect(window.X, window.Y, window.Width, TitleHeight * scale);
        panel.Bounds = window;
        panel.TitleBar = titleBar;
        commands.Add(Rect(window, window, BackgroundColor));
        commands.Add(Rect(titleBar, window, TitleColor));
        commands.Add(Text(new GuiPixelRect(window.X + (Padding * scale), window.Y, window.Width - (2f * Padding * scale), titleBar.Height), window, TextColor, (panel.Collapsed ? "+ " : "- ") + panel.Title, scale));
        if (panel.Collapsed)
        {
            return;
        }

        var left = window.X + (Padding * scale);
        var width = window.Width - (2f * Padding * scale);
        var cursor = window.Y + ((TitleHeight + Padding) * scale);
        foreach (var row in frame.Rows)
        {
            switch (row.Kind)
            {
                case DebugUiRowKind.Label:
                    commands.Add(Text(new GuiPixelRect(left, cursor, width, RowHeight * scale), window, TextColor, row.Text, scale));
                    cursor += RowHeight * scale;
                    break;
                case DebugUiRowKind.Section:
                    commands.Add(Text(new GuiPixelRect(left, cursor, width, RowHeight * scale), window, SectionColor, row.Text, scale));
                    cursor += RowHeight * scale;
                    break;
                case DebugUiRowKind.Button:
                    var body = new GuiPixelRect(left, cursor, width, RowHeight * scale);
                    commands.Add(Rect(body, window, row.Highlighted ? HighlightColor : ButtonColor));
                    commands.Add(Text(new GuiPixelRect(left + (ButtonInset * scale), cursor, width - (2f * ButtonInset * scale), RowHeight * scale), window, TextColor, row.Text, scale));
                    panel.Buttons.Add((row.Key, body));
                    cursor += RowHeight * scale;
                    break;
                default:
                    var box = new GuiPixelRect(left, cursor, width, GraphHeight * scale);
                    commands.Add(Rect(box, window, GraphBackColor));
                    var values = row.Values!;
                    var barWidth = values.Length == 0 ? 0f : box.Width / values.Length;
                    for (var i = 0; i < values.Length; i++)
                    {
                        var share = Math.Clamp(values[i] / row.Max, 0f, 1f);
                        var barHeight = box.Height * share;
                        commands.Add(Rect(new GuiPixelRect(box.X + (i * barWidth), box.Bottom - barHeight, barWidth, barHeight), window, BarColor));
                    }

                    cursor += GraphHeight * scale;
                    break;
            }
        }
    }

    private static GuiDrawCommand Rect(GuiPixelRect bounds, GuiPixelRect clip, Vector4 color) => new(GuiDrawKind.Rect, default, bounds, clip, color);

    private GuiDrawCommand Text(GuiPixelRect bounds, GuiPixelRect clip, Vector4 color, string text, float scale) =>
        new(GuiDrawKind.Text, default, bounds, clip, color, Font: Font, TextSize: FontSize * scale, Placement: GuiTextPlacement.MiddleLeft, Literal: new TextValue(text));

    private Panel Find(string id)
    {
        foreach (var panel in _panels)
        {
            if (panel.Id == id)
            {
                return panel;
            }
        }

        throw new ArgumentException($"There is no panel called {id}.", nameof(id));
    }

    private sealed class Panel(string id, string title, Action<DebugUiFrame> draw, float x, float y, float width, DebugUiFrame frame)
    {
        public string Id { get; } = id;

        public string Title { get; } = title;

        public Action<DebugUiFrame> Draw { get; } = draw;

        public DebugUiFrame Frame { get; } = frame;

        public float X { get; set; } = x;

        public float Y { get; set; } = y;

        public float Width { get; } = width;

        public bool Collapsed { get; set; }

        public GuiPixelRect Bounds { get; set; }

        public GuiPixelRect TitleBar { get; set; }

        public List<(string Key, GuiPixelRect Bounds)> Buttons { get; } = [];
    }
}
#endif
