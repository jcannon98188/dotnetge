using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DotNetGE.Input;

/// <summary>How a Binding turns controls into an Action value (ADR 0031).</summary>
[UnstableApi]
public enum BindingShape
{
    /// <summary>One control: a button, or an analogue control read as a number. Optional modifier controls make it a chord.</summary>
    Control = 0,

    /// <summary>A one-dimensional axis from two controls: the positive one minus the negative one.</summary>
    Axis = 1,

    /// <summary>A two-dimensional axis from two controls, one for each direction.</summary>
    Pair = 2,

    /// <summary>A two-dimensional axis from four controls: up, down, left and right, with up and right positive.</summary>
    Composite = 3,
}

/// <summary>The built-in processors a Binding can apply to its value, in order (ADR 0031). There are no custom processors in V1.</summary>
[UnstableApi]
public enum ProcessorKind
{
    /// <summary>Values smaller than the first argument read as zero and the rest is stretched over zero to one up to the second argument (default 1); radial for a two-dimensional value.</summary>
    Deadzone = 0,

    /// <summary>Multiplies by the first argument (and the second for Y; default the first).</summary>
    Scale = 1,

    /// <summary>Negates the value.</summary>
    Invert = 2,

    /// <summary>Negates X.</summary>
    InvertX = 3,

    /// <summary>Negates Y.</summary>
    InvertY = 4,

    /// <summary>Gives a two-dimensional value length one (the sign for a one-dimensional one), leaving zero as zero, so four keys give the same speed along a diagonal.</summary>
    Normalise = 5,
}

/// <summary>One processor of a Binding: a <see cref="ProcessorKind"/> and its arguments, written <c>deadzone(0.2)</c>, <c>scale(2,3)</c>, <c>invert</c> and so on.</summary>
[UnstableApi]
public readonly struct BindingProcessor : IEquatable<BindingProcessor>
{
    /// <summary>Creates a processor.</summary>
    public BindingProcessor(ProcessorKind kind, float first = 0f, float second = 0f)
    {
        Kind = kind;
        First = first;
        Second = second;
    }

    /// <summary>Which processor.</summary>
    public ProcessorKind Kind { get; }

    /// <summary>The first argument, when the kind has one.</summary>
    public float First { get; }

    /// <summary>The second argument, when the kind has one.</summary>
    public float Second { get; }

    /// <summary>A deadzone of <paramref name="minimum"/> up to <paramref name="maximum"/>.</summary>
    public static BindingProcessor Deadzone(float minimum, float maximum = 1f) => new(ProcessorKind.Deadzone, minimum, maximum);

    /// <summary>A scale by <paramref name="x"/> (and <paramref name="y"/> for Y).</summary>
    public static BindingProcessor Scale(float x, float? y = null) => new(ProcessorKind.Scale, x, y ?? x);

    /// <summary>The Invert processor.</summary>
    public static BindingProcessor Invert => new(ProcessorKind.Invert);

    /// <summary>The Normalise processor.</summary>
    public static BindingProcessor Normalise => new(ProcessorKind.Normalise);

    /// <summary>Reads a processor from its text.</summary>
    /// <returns>True when the text is a processor.</returns>
    public static bool TryParse(string? text, out BindingProcessor processor)
    {
        processor = default;
        if (text is null)
        {
            return false;
        }

        text = text.Trim();
        var open = text.IndexOf('(', StringComparison.Ordinal);
        var name = open < 0 ? text : text.Substring(0, open).Trim();
        var arguments = Array.Empty<float>();
        if (open >= 0)
        {
            if (!text.EndsWith(')'))
            {
                return false;
            }

            var inner = text.Substring(open + 1, text.Length - open - 2);
            var parts = inner.Split(',');
            arguments = new float[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out arguments[i]) || !float.IsFinite(arguments[i]))
                {
                    return false;
                }
            }
        }

        switch (name.ToLowerInvariant())
        {
            case "deadzone":
                if (arguments.Length is < 1 or > 2)
                {
                    return false;
                }

                var maximum = arguments.Length == 2 ? arguments[1] : 1f;
                if (arguments[0] < 0f || maximum <= arguments[0])
                {
                    return false;
                }

                processor = Deadzone(arguments[0], maximum);
                return true;
            case "scale":
                if (arguments.Length is < 1 or > 2)
                {
                    return false;
                }

                processor = Scale(arguments[0], arguments.Length == 2 ? arguments[1] : null);
                return true;
            case "invert":
                processor = new BindingProcessor(ProcessorKind.Invert);
                return arguments.Length == 0;
            case "invertx":
                processor = new BindingProcessor(ProcessorKind.InvertX);
                return arguments.Length == 0;
            case "inverty":
                processor = new BindingProcessor(ProcessorKind.InvertY);
                return arguments.Length == 0;
            case "normalise":
            case "normalize":
                processor = new BindingProcessor(ProcessorKind.Normalise);
                return arguments.Length == 0;
            default:
                return false;
        }
    }

    /// <inheritdoc />
    public bool Equals(BindingProcessor other) => Kind == other.Kind && First.Equals(other.First) && Second.Equals(other.Second);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is BindingProcessor other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine((int)Kind, First, Second);

    /// <summary>True when both are the same processor with the same arguments.</summary>
    public static bool operator ==(BindingProcessor left, BindingProcessor right) => left.Equals(right);

    /// <summary>True when they differ.</summary>
    public static bool operator !=(BindingProcessor left, BindingProcessor right) => !left.Equals(right);

    /// <summary>The processor as text in the form <see cref="TryParse"/> reads.</summary>
    public override string ToString() => Kind switch
    {
        ProcessorKind.Deadzone => "deadzone(" + Format(First) + "," + Format(Second) + ")",
        ProcessorKind.Scale => "scale(" + Format(First) + "," + Format(Second) + ")",
        ProcessorKind.Invert => "invert",
        ProcessorKind.InvertX => "invertX",
        ProcessorKind.InvertY => "invertY",
        _ => "normalise",
    };

    private static string Format(float value) => value.ToString("R", CultureInfo.InvariantCulture);
}

/// <summary>
/// One Binding of an Action: how some physical controls make its value (ADR 0031). Its <see cref="Id"/> is stable, so a Binding Overrides document can
/// replace the Binding of that id in the defaults. Immutable; <see cref="WithControl"/> makes a changed copy.
/// </summary>
[UnstableApi]
public sealed class Binding
{
    private static readonly InputControl[] NoControls = [];
    private static readonly BindingProcessor[] NoProcessors = [];

    private readonly InputControl[] _controls;
    private readonly InputControl[] _modifiers;
    private readonly BindingProcessor[] _processors;

    /// <summary>Creates a Binding.</summary>
    /// <param name="id">The stable id, unique among the Action's Bindings.</param>
    /// <param name="shape">How the controls make a value.</param>
    /// <param name="controls">One control for <see cref="BindingShape.Control"/>; negative and positive for <see cref="BindingShape.Axis"/>; X and Y for <see cref="BindingShape.Pair"/>; up, down, left and right for <see cref="BindingShape.Composite"/>.</param>
    /// <param name="modifiers">Controls that must all be held for the Binding to count: a chord. Only for <see cref="BindingShape.Control"/>.</param>
    /// <param name="processors">Processors applied in order.</param>
    /// <exception cref="ArgumentException">The control count does not fit the shape, or modifiers are given for another shape.</exception>
    public Binding(string id, BindingShape shape, IReadOnlyList<InputControl> controls, IReadOnlyList<InputControl>? modifiers = null, IReadOnlyList<BindingProcessor>? processors = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentNullException.ThrowIfNull(controls);
        if (!Enum.IsDefined(shape))
        {
            throw new ArgumentOutOfRangeException(nameof(shape));
        }

        var expected = shape switch
        {
            BindingShape.Control => 1,
            BindingShape.Axis => 2,
            BindingShape.Pair => 2,
            _ => 4,
        };
        if (controls.Count != expected)
        {
            throw new ArgumentException($"A {shape} Binding takes {expected} control(s) but {controls.Count} were given.", nameof(controls));
        }

        if (modifiers is { Count: > 0 } && shape != BindingShape.Control)
        {
            throw new ArgumentException("Only a single-control Binding can have modifiers.", nameof(modifiers));
        }

        Id = id;
        Shape = shape;
        _controls = Copy(controls) ?? NoControls;
        _modifiers = Copy(modifiers) ?? NoControls;
        _processors = Copy(processors) ?? NoProcessors;
    }

    /// <summary>The stable id, unique among the Action's Bindings.</summary>
    public string Id { get; }

    /// <summary>How the controls make a value.</summary>
    public BindingShape Shape { get; }

    /// <summary>The controls, in the order <see cref="Binding(string, BindingShape, IReadOnlyList{InputControl}, IReadOnlyList{InputControl}?, IReadOnlyList{BindingProcessor}?)"/> describes.</summary>
    public IReadOnlyList<InputControl> Controls => _controls;

    /// <summary>The modifiers of a chord, or none.</summary>
    public IReadOnlyList<InputControl> Modifiers => _modifiers;

    /// <summary>The processors, in the order they are applied.</summary>
    public IReadOnlyList<BindingProcessor> Processors => _processors;

    /// <summary>A Binding of one control, as in <c>{ "id": "jump", "control": "key:Space" }</c>.</summary>
    public static Binding Single(string id, InputControl control, IReadOnlyList<InputControl>? modifiers = null, IReadOnlyList<BindingProcessor>? processors = null) =>
        new(id, BindingShape.Control, [control], modifiers, processors);

    /// <summary>A one-dimensional axis from a negative and a positive control.</summary>
    public static Binding AxisOf(string id, InputControl negative, InputControl positive, IReadOnlyList<BindingProcessor>? processors = null) =>
        new(id, BindingShape.Axis, [negative, positive], null, processors);

    /// <summary>A two-dimensional axis from four controls, up and right positive.</summary>
    public static Binding CompositeOf(string id, InputControl up, InputControl down, InputControl left, InputControl right, IReadOnlyList<BindingProcessor>? processors = null) =>
        new(id, BindingShape.Composite, [up, down, left, right], null, processors);

    /// <summary>A two-dimensional axis from an X control and a Y control.</summary>
    public static Binding PairOf(string id, InputControl x, InputControl y, IReadOnlyList<BindingProcessor>? processors = null) =>
        new(id, BindingShape.Pair, [x, y], null, processors);

    /// <summary>The names of the parts a rebind can replace in a Binding of this shape: <c>control</c>; <c>negative</c> and <c>positive</c>; <c>x</c> and <c>y</c>; <c>up</c>, <c>down</c>, <c>left</c> and <c>right</c>.</summary>
    public IReadOnlyList<string> Parts => PartNames(Shape);

    /// <summary>A copy of this Binding with the control of the part <paramref name="part"/> replaced; the modifiers of a chord are replaced too for a single-control Binding.</summary>
    /// <param name="part">One of <see cref="Parts"/>; null names the only part of a single-control Binding.</param>
    /// <param name="control">The new control.</param>
    /// <param name="modifiers">The chord's new modifiers (only for a single-control Binding); null keeps the current ones.</param>
    /// <exception cref="ArgumentException">The Binding has no such part.</exception>
    public Binding WithControl(string? part, InputControl control, IReadOnlyList<InputControl>? modifiers = null)
    {
        var names = PartNames(Shape);
        var index = part is null ? (Shape == BindingShape.Control ? 0 : -1) : Array.IndexOf(names, part);
        if (index < 0)
        {
            throw new ArgumentException($"The {Shape} Binding '{Id}' has no part '{part}'; its parts are {string.Join(", ", names)}.", nameof(part));
        }

        var controls = (InputControl[])_controls.Clone();
        controls[index] = control;
        return new Binding(Id, Shape, controls, Shape == BindingShape.Control ? modifiers ?? _modifiers : null, _processors);
    }

    /// <summary>A copy with other processors.</summary>
    public Binding WithProcessors(IReadOnlyList<BindingProcessor> processors) => new(Id, Shape, _controls, _modifiers, processors);

    /// <summary>True when this Binding reads <paramref name="control"/> (as a control or a modifier).</summary>
    public bool Uses(InputControl control)
    {
        foreach (var c in _controls)
        {
            if (c == control)
            {
                return true;
            }
        }

        foreach (var m in _modifiers)
        {
            if (m == control)
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public override string ToString() => Id + ": " + string.Join(", ", _controls);

    internal void WriteJson(StringBuilder text, string indent, string? action)
    {
        text.Append(indent).Append("{ ");
        if (action is not null)
        {
            text.Append("\"action\": ").Append(Quote(action)).Append(", ");
        }

        text.Append("\"id\": ").Append(Quote(Id));
        var names = PartNames(Shape);
        if (Shape == BindingShape.Control)
        {
            text.Append(", \"control\": ").Append(Quote(_controls[0].ToString()));
        }
        else
        {
            for (var i = 0; i < names.Length; i++)
            {
                text.Append(", ").Append(Quote(names[i])).Append(": ").Append(Quote(_controls[i].ToString()));
            }
        }

        if (_modifiers.Length > 0)
        {
            text.Append(", \"with\": [");
            for (var i = 0; i < _modifiers.Length; i++)
            {
                text.Append(i == 0 ? "" : ", ").Append(Quote(_modifiers[i].ToString()));
            }

            text.Append(']');
        }

        if (_processors.Length > 0)
        {
            text.Append(", \"processors\": [");
            for (var i = 0; i < _processors.Length; i++)
            {
                text.Append(i == 0 ? "" : ", ").Append(Quote(_processors[i].ToString()));
            }

            text.Append(']');
        }

        text.Append(" }");
    }

    internal static Binding ReadJson(JsonElement element, string where)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException(where + ": a Binding is an object.");
        }

        string? id = null;
        var fields = new Dictionary<string, InputControl>(StringComparer.Ordinal);
        var modifiers = new List<InputControl>();
        var processors = new List<BindingProcessor>();
        foreach (var property in element.EnumerateObject())
        {
            switch (property.Name)
            {
                case "id":
                    id = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
                    break;
                case "control" or "negative" or "positive" or "x" or "y" or "up" or "down" or "left" or "right":
                    fields[property.Name] = ReadControl(property.Value, where, property.Name);
                    break;
                case "with":
                    if (property.Value.ValueKind != JsonValueKind.Array)
                    {
                        throw new FormatException(where + ": 'with' is a list of controls.");
                    }

                    foreach (var item in property.Value.EnumerateArray())
                    {
                        modifiers.Add(ReadControl(item, where, "with"));
                    }

                    break;
                case "processors":
                    if (property.Value.ValueKind != JsonValueKind.Array)
                    {
                        throw new FormatException(where + ": 'processors' is a list of processors.");
                    }

                    foreach (var item in property.Value.EnumerateArray())
                    {
                        var text = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
                        if (!BindingProcessor.TryParse(text, out var processor))
                        {
                            throw new FormatException(where + ": '" + text + "' is not a processor (deadzone(min[,max]), scale(x[,y]), invert, invertX, invertY or normalise).");
                        }

                        processors.Add(processor);
                    }

                    break;
            }
        }

        if (string.IsNullOrEmpty(id))
        {
            throw new FormatException(where + ": a Binding needs a non-empty \"id\".");
        }

        where += " binding '" + id + "'";
        BindingShape shape;
        string[] parts;
        if (fields.ContainsKey("control"))
        {
            shape = BindingShape.Control;
            parts = ["control"];
        }
        else if (fields.ContainsKey("negative") || fields.ContainsKey("positive"))
        {
            shape = BindingShape.Axis;
            parts = ["negative", "positive"];
        }
        else if (fields.ContainsKey("x") || fields.ContainsKey("y"))
        {
            shape = BindingShape.Pair;
            parts = ["x", "y"];
        }
        else if (fields.ContainsKey("up") || fields.ContainsKey("down") || fields.ContainsKey("left") || fields.ContainsKey("right"))
        {
            shape = BindingShape.Composite;
            parts = ["up", "down", "left", "right"];
        }
        else
        {
            throw new FormatException(where + ": it names no control (use control, negative and positive, x and y, or up, down, left and right).");
        }

        var controls = new InputControl[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!fields.TryGetValue(parts[i], out controls[i]))
            {
                throw new FormatException(where + ": a " + shape + " Binding needs '" + parts[i] + "'.");
            }
        }

        if (fields.Count != parts.Length)
        {
            throw new FormatException(where + ": it mixes the fields of different shapes.");
        }

        if (modifiers.Count > 0 && shape != BindingShape.Control)
        {
            throw new FormatException(where + ": only a single-control Binding can have 'with' modifiers.");
        }

        return new Binding(id, shape, controls, modifiers, processors);
    }

    internal static string Quote(string text)
    {
        var quoted = new StringBuilder("\"");
        foreach (var c in text)
        {
            switch (c)
            {
                case '"':
                    quoted.Append("\\\"");
                    break;
                case '\\':
                    quoted.Append("\\\\");
                    break;
                case '\n':
                    quoted.Append("\\n");
                    break;
                case '\r':
                    quoted.Append("\\r");
                    break;
                case '\t':
                    quoted.Append("\\t");
                    break;
                default:
                    if (c < 0x20)
                    {
                        quoted.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        quoted.Append(c);
                    }

                    break;
            }
        }

        return quoted.Append('"').ToString();
    }

    private static InputControl ReadControl(JsonElement element, string where, string field)
    {
        var text = element.ValueKind == JsonValueKind.String ? element.GetString() : null;
        if (!InputControl.TryParse(text, out var control))
        {
            throw new FormatException(where + ": '" + text + "' in '" + field + "' is not a control (such as key:Space, mouse:Left, pad:South or padaxis:LeftX).");
        }

        return control;
    }

    private static string[] PartNames(BindingShape shape) => shape switch
    {
        BindingShape.Control => ["control"],
        BindingShape.Axis => ["negative", "positive"],
        BindingShape.Pair => ["x", "y"],
        _ => ["up", "down", "left", "right"],
    };

    private static T[]? Copy<T>(IReadOnlyList<T>? source)
    {
        if (source is null || source.Count == 0)
        {
            return null;
        }

        var copy = new T[source.Count];
        for (var i = 0; i < copy.Length; i++)
        {
            copy[i] = source[i];
        }

        return copy;
    }
}

/// <summary>
/// The default Bindings of a Game: for each Action by its full name (<c>Map.Action</c>), the list of its <see cref="Binding"/>s. Read from a
/// <c>.bindings</c> document in the one text syntax of ADR 0023, JSON with comments and trailing commas:
/// <code>
/// { "actions": { "Gameplay.Jump": [ { "id": "kb", "control": "key:Space" }, { "id": "pad", "control": "pad:South" } ] } }
/// </code>
/// </summary>
[UnstableApi]
public sealed class BindingSet
{
    private static readonly JsonDocumentOptions ReadOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private readonly SortedDictionary<string, Binding[]> _byAction = new(StringComparer.Ordinal);

    /// <summary>Creates a set from <paramref name="bindings"/>, which maps each Action's full name to its Bindings.</summary>
    /// <exception cref="ArgumentException">An Action lists two Bindings with the same id.</exception>
    public BindingSet(IEnumerable<KeyValuePair<string, IReadOnlyList<Binding>>> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        foreach (var (action, list) in bindings)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var binding in list)
            {
                if (!seen.Add(binding.Id))
                {
                    throw new ArgumentException($"The Action {action} has two Bindings with the id '{binding.Id}'.", nameof(bindings));
                }
            }

            _byAction[action] = [.. list];
        }
    }

    /// <summary>A set with no Bindings.</summary>
    public static BindingSet Empty { get; } = new([]);

    /// <summary>The full names of the Actions that have Bindings, in ordinal order.</summary>
    public IReadOnlyCollection<string> Actions => _byAction.Keys;

    /// <summary>Reads a <c>.bindings</c> document.</summary>
    /// <exception cref="FormatException">The text is not valid JSON, or a Binding is wrong; the message says where.</exception>
    public static BindingSet Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, ReadOptions);
        }
        catch (JsonException exception)
        {
            throw new FormatException("The bindings are not valid JSON: " + exception.Message, exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("The bindings document is an object with an \"actions\" member.");
            }

            var map = new List<KeyValuePair<string, IReadOnlyList<Binding>>>();
            if (root.TryGetProperty("actions", out var actions))
            {
                if (actions.ValueKind != JsonValueKind.Object)
                {
                    throw new FormatException("\"actions\" is an object from Action names to lists of Bindings.");
                }

                foreach (var action in actions.EnumerateObject())
                {
                    if (action.Value.ValueKind != JsonValueKind.Array)
                    {
                        throw new FormatException("The Action '" + action.Name + "' lists its Bindings in an array.");
                    }

                    var bindings = new List<Binding>();
                    foreach (var item in action.Value.EnumerateArray())
                    {
                        bindings.Add(Binding.ReadJson(item, "Action '" + action.Name + "'"));
                    }

                    map.Add(new KeyValuePair<string, IReadOnlyList<Binding>>(action.Name, bindings));
                }
            }

            try
            {
                return new BindingSet(map);
            }
            catch (ArgumentException exception)
            {
                throw new FormatException(exception.Message, exception);
            }
        }
    }

    /// <summary>Reads a <c>.bindings</c> document without throwing.</summary>
    /// <returns>True when the text was read; otherwise <paramref name="error"/> says why.</returns>
    public static bool TryParse(string text, out BindingSet set, out string error)
    {
        try
        {
            set = Parse(text);
            error = string.Empty;
            return true;
        }
        catch (FormatException exception)
        {
            set = Empty;
            error = exception.Message;
            return false;
        }
    }

    /// <summary>The Bindings of the Action <paramref name="action"/> (<c>Map.Action</c>); empty when it has none.</summary>
    public IReadOnlyList<Binding> BindingsOf(string action) => _byAction.TryGetValue(action, out var list) ? list : [];

    /// <summary>The set as a <c>.bindings</c> document, with Actions in ordinal order.</summary>
    public string ToText()
    {
        var text = new StringBuilder("{\n  \"version\": 1,\n  \"actions\": {\n");
        var first = true;
        foreach (var (action, list) in _byAction)
        {
            text.Append(first ? string.Empty : ",\n").Append("    ").Append(Binding.Quote(action)).Append(": [\n");
            first = false;
            for (var i = 0; i < list.Length; i++)
            {
                list[i].WriteJson(text, "      ", null);
                text.Append(i + 1 < list.Length ? ",\n" : "\n");
            }

            text.Append("    ]");
        }

        return text.Append("\n  }\n}\n").ToString();
    }

    internal IEnumerable<KeyValuePair<string, Binding[]>> Entries => _byAction;
}

/// <summary>
/// The player's changes to the default Bindings: a list of full replacements, each naming an Action and the id of the Binding it replaces (or adds when
/// the defaults have no such id). Stored in the user-data Storage Area as a JSON document and overlaid on the defaults by Action name and Binding id
/// (ADR 0031).
/// </summary>
[UnstableApi]
public sealed class BindingOverrides
{
    private static readonly JsonDocumentOptions ReadOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private readonly SortedDictionary<(string Action, string Id), Binding> _entries = new(new KeyComparer());

    /// <summary>How many Bindings are overridden.</summary>
    public int Count => _entries.Count;

    /// <summary>Reads a Binding Overrides document.</summary>
    /// <exception cref="FormatException">The text is not a valid document; the message says where.</exception>
    public static BindingOverrides Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, ReadOptions);
        }
        catch (JsonException exception)
        {
            throw new FormatException("The Binding Overrides are not valid JSON: " + exception.Message, exception);
        }

        using (document)
        {
            var result = new BindingOverrides();
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("The Binding Overrides document is an object with an \"overrides\" member.");
            }

            if (document.RootElement.TryGetProperty("overrides", out var list))
            {
                if (list.ValueKind != JsonValueKind.Array)
                {
                    throw new FormatException("\"overrides\" is an array.");
                }

                foreach (var item in list.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(action.GetString()))
                    {
                        throw new FormatException("Each override names its Action in \"action\".");
                    }

                    var name = action.GetString()!;
                    result.Set(name, Binding.ReadJson(item, "Override of '" + name + "'"));
                }
            }

            return result;
        }
    }

    /// <summary>Replaces the Binding with <paramref name="binding"/>'s id of the Action <paramref name="action"/> (<c>Map.Action</c>), or adds it.</summary>
    public void Set(string action, Binding binding)
    {
        ArgumentException.ThrowIfNullOrEmpty(action);
        ArgumentNullException.ThrowIfNull(binding);
        _entries[(action, binding.Id)] = binding;
    }

    /// <summary>Drops the override of the Binding <paramref name="id"/> of <paramref name="action"/>, so the default applies again.</summary>
    /// <returns>True when there was one.</returns>
    public bool Remove(string action, string id) => _entries.Remove((action, id));

    /// <summary>Drops every override.</summary>
    public void Clear() => _entries.Clear();

    /// <summary>The override of the Binding <paramref name="id"/> of <paramref name="action"/>, or null.</summary>
    public Binding? Find(string action, string id) => _entries.TryGetValue((action, id), out var binding) ? binding : null;

    /// <summary>The document, canonical: overrides in the order of Action name and then Binding id.</summary>
    public string ToText()
    {
        var text = new StringBuilder("{\n  \"version\": 1,\n  \"overrides\": [");
        var first = true;
        foreach (var ((action, _), binding) in _entries)
        {
            text.Append(first ? "\n" : ",\n");
            first = false;
            binding.WriteJson(text, "    ", action);
        }

        return text.Append(first ? "]\n}\n" : "\n  ]\n}\n").ToString();
    }

    internal IEnumerable<KeyValuePair<(string Action, string Id), Binding>> Entries => _entries;

    private sealed class KeyComparer : IComparer<(string Action, string Id)>
    {
        public int Compare((string Action, string Id) x, (string Action, string Id) y)
        {
            var byAction = string.CompareOrdinal(x.Action, y.Action);
            return byAction != 0 ? byAction : string.CompareOrdinal(x.Id, y.Id);
        }
    }
}
