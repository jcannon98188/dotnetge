using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DotNetGE.Scenes;

/// <summary>
/// The Scene text syntax (ADR 0023): JSON with comments and trailing commas allowed, so a Scene diffs and merges as text.
/// <code>
/// {
///   "entities": [
///     { "name": "player", "components": { "Game.Position": { "X": 1, "Y": 2 }, "Game.Frozen": {} } },
///     { "name": "hat", "parent": "player", "components": { "Game.Label": { "Heading": { "Title": "Hat" } } } },
///     { "name": "torch", "scene": "scenes/torch.scene", "overrides": [ { "entity": "flame", "component": "Game.Light", "field": "Intensity", "value": 2 } ] }
///   ]
/// }
/// </code>
/// An Entity lists its Components by full C# name with the fields it sets (a nested struct's fields nest as objects, and unlisted fields are zero); an Entity names its
/// parent by local name; a node with <c>scene</c> instances another Scene Asset and may override values inside it. Enum fields take their number, an Entity field the local name
/// of an Entity of the Scene, an Asset Reference field an Asset path, and a text field a string.
/// </summary>
[UnstableApi]
public static class SceneText
{
    /// <summary>Reads Scene text. A syntax problem is added to <paramref name="diagnostics"/> as <see cref="SceneDiagnostic.SyntaxError"/> and the method returns false.</summary>
    /// <param name="path">The Scene Asset's path, as diagnostics name it.</param>
    /// <param name="text">The Scene text.</param>
    /// <param name="document">The Scene read; whatever could be read when the method returns false.</param>
    /// <param name="diagnostics">Where problems are added.</param>
    public static bool TryParse(string path, string text, out SceneDocument document, ICollection<SceneDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(diagnostics);
        document = new SceneDocument();
        var errors = 0;
        void Fail(string message)
        {
            errors++;
            diagnostics.Add(new SceneDiagnostic(SceneDiagnostic.SyntaxError, path, message));
        }

        JsonDocument parsed;
        try
        {
            parsed = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException exception)
        {
            Fail($"The Scene is not valid JSON: {exception.Message}");
            return false;
        }

        using (parsed)
        {
            var root = parsed.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                Fail("A Scene is a JSON object with an \"entities\" array.");
                return false;
            }

            foreach (var property in root.EnumerateObject())
            {
                if (property.Name != "entities")
                {
                    Fail($"The Scene has an unknown key '{property.Name}'; the only key is \"entities\".");
                }
                else if (property.Value.ValueKind != JsonValueKind.Array)
                {
                    Fail("\"entities\" must be an array.");
                }
                else
                {
                    var index = 0;
                    foreach (var element in property.Value.EnumerateArray())
                    {
                        ReadNode(element, index++, document, Fail);
                    }
                }
            }
        }

        return errors == 0;
    }

    /// <summary>Writes <paramref name="document"/> as canonical Scene text: two-space indent, LF line ends, a final newline, keys in a fixed order, nested struct fields nested. The same document always gives the same text.</summary>
    public static string Write(SceneDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("entities");
            foreach (var node in document.Nodes)
            {
                WriteNode(writer, node);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static void ReadNode(JsonElement element, int index, SceneDocument document, Action<string> fail)
    {
        var label = $"entities[{index}]";
        if (element.ValueKind != JsonValueKind.Object)
        {
            fail($"{label} must be an object.");
            return;
        }

        var node = new SceneNode();
        foreach (var property in element.EnumerateObject())
        {
            switch (property.Name)
            {
                case "name":
                    node.Name = ReadString(property, label, fail);
                    break;
                case "parent":
                    node.Parent = ReadString(property, label, fail);
                    break;
                case "scene":
                    node.Scene = ReadString(property, label, fail);
                    break;
                case "components":
                    ReadComponents(property.Value, label, node, fail);
                    break;
                case "overrides":
                    ReadOverrides(property.Value, label, node, fail);
                    break;
                default:
                    fail($"{label} has an unknown key '{property.Name}'; the keys are name, parent, components, scene and overrides.");
                    break;
            }
        }

        document.Nodes.Add(node);
    }

    private static string? ReadString(JsonProperty property, string label, Action<string> fail)
    {
        if (property.Value.ValueKind == JsonValueKind.String)
        {
            return property.Value.GetString();
        }

        fail($"{label}: \"{property.Name}\" must be a string.");
        return null;
    }

    private static void ReadComponents(JsonElement element, string label, SceneNode node, Action<string> fail)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            fail($"{label}: \"components\" must be an object from Component type name to its fields.");
            return;
        }

        foreach (var property in element.EnumerateObject())
        {
            var component = new SceneComponent(property.Name.Length == 0 ? "?" : property.Name);
            if (property.Value.ValueKind != JsonValueKind.Object)
            {
                fail($"{label}: the Component '{property.Name}' must be an object of its fields; use {{}} for a Tag.");
            }
            else
            {
                Flatten(property.Value, string.Empty, component, $"{label}.{property.Name}", fail);
            }

            node.Components.Add(component);
        }
    }

    private static void Flatten(JsonElement element, string prefix, SceneComponent component, string label, Action<string> fail)
    {
        foreach (var property in element.EnumerateObject())
        {
            var path = prefix.Length == 0 ? property.Name : prefix + "." + property.Name;
            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                Flatten(property.Value, path, component, label, fail);
            }
            else if (TryReadValue(property.Value, out var value))
            {
                component.Fields.Add(new KeyValuePair<string, SceneValue>(path, value));
            }
            else
            {
                fail($"{label}: the field '{path}' must be a boolean, number, string, null or an object of nested fields.");
            }
        }
    }

    private static void ReadOverrides(JsonElement element, string label, SceneNode node, Action<string> fail)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            fail($"{label}: \"overrides\" must be an array.");
            return;
        }

        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            var where = $"{label}.overrides[{index++}]";
            if (item.ValueKind != JsonValueKind.Object)
            {
                fail($"{where} must be an object with entity, component, field and value.");
                continue;
            }

            string? entity = null, component = null, field = null;
            var value = SceneValue.Null;
            var hasValue = false;
            foreach (var property in item.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "entity":
                        entity = ReadString(property, where, fail);
                        break;
                    case "component":
                        component = ReadString(property, where, fail);
                        break;
                    case "field":
                        field = ReadString(property, where, fail);
                        break;
                    case "value":
                        hasValue = TryReadValue(property.Value, out value);
                        if (!hasValue)
                        {
                            fail($"{where}: \"value\" must be a boolean, number, string or null.");
                        }

                        break;
                    default:
                        fail($"{where} has an unknown key '{property.Name}'.");
                        break;
                }
            }

            if (entity is null || component is null || field is null || !hasValue)
            {
                fail($"{where} needs a valid entity, component, field and value.");
                continue;
            }

            node.Overrides.Add(new SceneOverride(entity, component, field, value));
        }
    }

    private static bool TryReadValue(JsonElement element, out SceneValue value)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.True:
                value = SceneValue.Of(true);
                return true;
            case JsonValueKind.False:
                value = SceneValue.Of(false);
                return true;
            case JsonValueKind.Null:
                value = SceneValue.Null;
                return true;
            case JsonValueKind.String:
                value = SceneValue.Of(element.GetString());
                return true;
            case JsonValueKind.Number:
                var raw = element.GetRawText();
                if (raw.AsSpan().IndexOfAny(".eE") < 0)
                {
                    if (element.TryGetInt64(out var integer))
                    {
                        value = SceneValue.Of(integer);
                        return true;
                    }

                    if (element.TryGetUInt64(out var unsigned))
                    {
                        value = SceneValue.Of(unsigned);
                        return true;
                    }
                }

                value = SceneValue.Of(element.GetDouble());
                return true;
            default:
                value = default;
                return false;
        }
    }

    private static void WriteNode(Utf8JsonWriter writer, SceneNode node)
    {
        writer.WriteStartObject();
        if (node.Name is not null)
        {
            writer.WriteString("name", node.Name);
        }

        if (node.Parent is not null)
        {
            writer.WriteString("parent", node.Parent);
        }

        if (node.Scene is not null)
        {
            writer.WriteString("scene", node.Scene);
        }

        if (node.Components.Count > 0)
        {
            writer.WriteStartObject("components");
            foreach (var component in node.Components)
            {
                writer.WritePropertyName(component.Type);
                WriteFields(writer, component);
            }

            writer.WriteEndObject();
        }

        if (node.Overrides.Count > 0)
        {
            writer.WriteStartArray("overrides");
            foreach (var item in node.Overrides)
            {
                writer.WriteStartObject();
                writer.WriteString("entity", item.Entity);
                writer.WriteString("component", item.Component);
                writer.WriteString("field", item.Field);
                writer.WritePropertyName("value");
                WriteValue(writer, item.Value);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }

    private static void WriteFields(Utf8JsonWriter writer, SceneComponent component)
    {
        var root = new FieldTree();
        foreach (var pair in component.Fields)
        {
            var at = root;
            foreach (var segment in pair.Key.Split('.'))
            {
                at = at.Child(segment);
            }

            at.Leaf = pair.Value;
            at.HasLeaf = true;
        }

        WriteTree(writer, root);
    }

    private static void WriteTree(Utf8JsonWriter writer, FieldTree tree)
    {
        writer.WriteStartObject();
        foreach (var name in tree.Order)
        {
            var child = tree.Children[name];
            writer.WritePropertyName(name);
            if (child.Order.Count > 0)
            {
                WriteTree(writer, child);
            }
            else
            {
                WriteValue(writer, child.Leaf);
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteValue(Utf8JsonWriter writer, SceneValue value)
    {
        switch (value.Kind)
        {
            case SceneValueKind.Null:
                writer.WriteNullValue();
                break;
            case SceneValueKind.Bool:
                writer.WriteBooleanValue(value.Bool);
                break;
            case SceneValueKind.Integer:
                writer.WriteNumberValue(value.Integer);
                break;
            case SceneValueKind.Unsigned:
                writer.WriteNumberValue(unchecked((ulong)value.Integer));
                break;
            case SceneValueKind.Float:
                writer.WriteRawValue(FormatFloat(value.Float));
                break;
            case SceneValueKind.String:
                writer.WriteStringValue(value.Text);
                break;
            default:
                throw new ArgumentException("A live Entity handle cannot be written to Scene text: it belongs to one World.", nameof(value));
        }
    }

    private static string FormatFloat(double number)
    {
        if (!double.IsFinite(number))
        {
            throw new ArgumentException("JSON cannot hold a number that is not finite.", nameof(number));
        }

        var text = number.ToString("R", CultureInfo.InvariantCulture);
        return text.AsSpan().IndexOfAny(".eE") < 0 ? text + ".0" : text;
    }

    private sealed class FieldTree
    {
        public Dictionary<string, FieldTree> Children { get; } = new(StringComparer.Ordinal);

        public List<string> Order { get; } = [];

        public SceneValue Leaf { get; set; }

        public bool HasLeaf { get; set; }

        public FieldTree Child(string name)
        {
            if (!Children.TryGetValue(name, out var child))
            {
                child = new FieldTree();
                Children.Add(name, child);
                Order.Add(name);
            }

            return child;
        }
    }
}
