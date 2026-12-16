using System;
using System.Collections.Generic;
using System.Numerics;

namespace DotNetGE.Gui;

/// <summary>
/// A Theme (ADR 0012): a set of <see cref="GuiStyle"/>s a GUI tree takes its looks from. It names a default Style for each <see cref="GuiRole"/>, and any Style it holds can be picked by id through a
/// node's <see cref="GuiLook.Style"/>. A <see cref="GuiRoot"/> selects its Theme by id, so swapping a Theme restyles a tree without touching its nodes. <see cref="CreateDark"/> and
/// <see cref="CreateLight"/> make the two built-in Themes; a Game builds its own with <see cref="Add"/> and <see cref="SetDefault"/>.
/// </summary>
[UnstableApi]
public sealed class GuiTheme
{
    /// <summary>The id of the Style the built-in Themes use for plain nodes (Container, Text and Image).</summary>
    public const ulong PlainStyleId = 1;

    /// <summary>The id of the Style the built-in Themes use for Buttons.</summary>
    public const ulong ButtonStyleId = 2;

    /// <summary>The id of the Style the built-in Themes use for Toggles, Sliders and Progress Bars.</summary>
    public const ulong ControlStyleId = 3;

    /// <summary>The id of the Style the built-in Themes use for Text Inputs.</summary>
    public const ulong InputStyleId = 4;

    /// <summary>The id of the Style the built-in Themes use for Scroll Areas.</summary>
    public const ulong ScrollStyleId = 5;

    private readonly Dictionary<ulong, GuiStyle> _styles = [];
    private readonly GuiStyle?[] _roleDefaults = new GuiStyle?[Enum.GetValues<GuiRole>().Length];

    /// <summary>Makes an empty Theme.</summary>
    /// <param name="id">The Theme's id, which <see cref="GuiRoot.Theme"/> names.</param>
    /// <param name="fallback">The Style of a role that has no default.</param>
    public GuiTheme(ulong id, GuiStyle fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        Id = id;
        Fallback = fallback;
        _styles[fallback.Id] = fallback;
    }

    /// <summary>The Theme's id.</summary>
    public ulong Id { get; }

    /// <summary>The Style of a role that has no default Style.</summary>
    public GuiStyle Fallback { get; }

    /// <summary>The Styles the Theme holds.</summary>
    public IReadOnlyCollection<GuiStyle> Styles => _styles.Values;

    /// <summary>Adds a Style, or replaces the one with the same id.</summary>
    public GuiTheme Add(GuiStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        _styles[style.Id] = style;
        return this;
    }

    /// <summary>Makes <paramref name="style"/> (added if need be) the default Style of <paramref name="role"/>.</summary>
    public GuiTheme SetDefault(GuiRole role, GuiStyle style)
    {
        Add(style);
        _roleDefaults[(int)role] = style;
        return this;
    }

    /// <summary>The Style with this id, if the Theme holds it.</summary>
    public bool TryGetStyle(ulong id, out GuiStyle style)
    {
        if (_styles.TryGetValue(id, out var found))
        {
            style = found;
            return true;
        }

        style = Fallback;
        return false;
    }

    /// <summary>
    /// The Style a node of <paramref name="role"/> draws with: the one its <see cref="GuiLook.Style"/> names if the Theme holds it, otherwise the Theme's default for the role, otherwise the Fallback.
    /// A Style id the Theme does not know is not an error: a node may name a Style only some Themes define.
    /// </summary>
    public GuiStyle Resolve(GuiRole role, ulong styleId) =>
        styleId != 0 && _styles.TryGetValue(styleId, out var named) ? named : _roleDefaults[(int)role] ?? Fallback;

    /// <summary>A dark Theme: light text on dark panels with a blue accent.</summary>
    /// <param name="id">The id to give the Theme.</param>
    public static GuiTheme CreateDark(ulong id) => Create(
        id,
        panel: new Vector4(0.10f, 0.11f, 0.14f, 0.92f),
        raised: new Vector4(0.20f, 0.22f, 0.28f, 1f),
        hover: new Vector4(0.28f, 0.31f, 0.40f, 1f),
        press: new Vector4(0.13f, 0.15f, 0.20f, 1f),
        edge: new Vector4(0.36f, 0.40f, 0.50f, 1f),
        text: new Vector4(0.92f, 0.94f, 0.98f, 1f),
        accent: new Vector4(0.25f, 0.55f, 0.95f, 1f),
        focus: new Vector4(1.00f, 0.80f, 0.25f, 1f));

    /// <summary>A light Theme: dark text on pale panels with a blue accent.</summary>
    /// <param name="id">The id to give the Theme.</param>
    public static GuiTheme CreateLight(ulong id) => Create(
        id,
        panel: new Vector4(0.94f, 0.95f, 0.97f, 0.96f),
        raised: new Vector4(0.86f, 0.88f, 0.92f, 1f),
        hover: new Vector4(0.78f, 0.82f, 0.90f, 1f),
        press: new Vector4(0.66f, 0.71f, 0.82f, 1f),
        edge: new Vector4(0.55f, 0.60f, 0.70f, 1f),
        text: new Vector4(0.08f, 0.09f, 0.12f, 1f),
        accent: new Vector4(0.10f, 0.40f, 0.85f, 1f),
        focus: new Vector4(0.85f, 0.45f, 0.05f, 1f));

    private static GuiTheme Create(ulong id, Vector4 panel, Vector4 raised, Vector4 hover, Vector4 press, Vector4 edge, Vector4 text, Vector4 accent, Vector4 focus)
    {
        var clear = Vector4.Zero;
        var fade = new Vector4(text.X, text.Y, text.Z, 0.4f);
        var plain = new GuiStyle(PlainStyleId, new GuiVisual(clear, clear, 0f, text, accent))
        {
            Disabled = new GuiVisual(clear, clear, 0f, fade, fade),
        };
        var button = new GuiStyle(ButtonStyleId, new GuiVisual(raised, edge, 1f, text, accent))
        {
            Hovered = new GuiVisual(hover, edge, 1f, text, accent),
            Pressed = new GuiVisual(press, edge, 1f, text, accent),
            Focused = new GuiVisual(raised, focus, 2f, text, accent),
            Disabled = new GuiVisual(panel, edge * new Vector4(1f, 1f, 1f, 0.5f), 1f, fade, fade),
        };
        var control = new GuiStyle(ControlStyleId, new GuiVisual(raised, edge, 1f, text, accent))
        {
            Hovered = new GuiVisual(hover, edge, 1f, text, accent),
            Pressed = new GuiVisual(press, edge, 1f, text, accent),
            Focused = new GuiVisual(raised, focus, 2f, text, accent),
            Disabled = new GuiVisual(panel, edge * new Vector4(1f, 1f, 1f, 0.5f), 1f, fade, fade),
        };
        var input = new GuiStyle(InputStyleId, new GuiVisual(panel, edge, 1f, text, accent))
        {
            Hovered = new GuiVisual(panel, hover, 1f, text, accent),
            Pressed = new GuiVisual(panel, focus, 1f, text, accent),
            Focused = new GuiVisual(panel, focus, 2f, text, accent),
            Disabled = new GuiVisual(panel, edge * new Vector4(1f, 1f, 1f, 0.5f), 1f, fade, fade),
        };
        var scroll = new GuiStyle(ScrollStyleId, new GuiVisual(panel, edge, 1f, text, accent))
        {
            Disabled = new GuiVisual(panel, edge * new Vector4(1f, 1f, 1f, 0.5f), 1f, fade, fade),
        };
        return new GuiTheme(id, plain)
            .SetDefault(GuiRole.Container, plain)
            .SetDefault(GuiRole.Text, plain)
            .SetDefault(GuiRole.Image, plain)
            .SetDefault(GuiRole.Button, button)
            .SetDefault(GuiRole.Toggle, control)
            .SetDefault(GuiRole.Slider, control)
            .SetDefault(GuiRole.ProgressBar, control)
            .SetDefault(GuiRole.TextInput, input)
            .SetDefault(GuiRole.ScrollArea, scroll);
    }
}

/// <summary>The Themes a <see cref="GuiService"/> knows, by id. Id 0 is the default Theme, which is the dark built-in until a Game sets another.</summary>
[UnstableApi]
public sealed class GuiThemeSet
{
    private readonly Dictionary<ulong, GuiTheme> _themes = [];
    private GuiTheme _default;

    /// <summary>Makes a set that holds the dark built-in Theme as its default.</summary>
    public GuiThemeSet()
    {
        _default = GuiTheme.CreateDark(0);
    }

    /// <summary>The Theme a <see cref="GuiRoot"/> with <see cref="GuiRoot.Theme"/> 0 uses, and the one an unknown id falls back to.</summary>
    public GuiTheme Default
    {
        get => _default;
        set => _default = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Adds a Theme under its id (not 0, which is the default), replacing one with the same id.</summary>
    public void Add(GuiTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentOutOfRangeException.ThrowIfZero(theme.Id);
        _themes[theme.Id] = theme;
    }

    /// <summary>The Theme for a root's <see cref="GuiRoot.Theme"/>: the default for 0 or an id nobody added.</summary>
    public GuiTheme Get(ulong id) => id != 0 && _themes.TryGetValue(id, out var theme) ? theme : _default;
}
