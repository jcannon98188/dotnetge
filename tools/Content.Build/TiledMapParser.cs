using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace DotNetGE.Content.Build;

/// <summary>Raised when a Tiled map, or a file it refers to, cannot be imported. The message says what is wrong and what to change.</summary>
public sealed class TiledMapException : Exception
{
    /// <summary>Creates the exception.</summary>
    public TiledMapException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// One element of a Tiled file in a form that does not depend on the file's syntax: the JSON form (<c>.tmj</c>, <c>.tsj</c>) and the XML form (<c>.tmx</c>, <c>.tsx</c>) both read into these, named as
/// the JSON form names things, so that the importer has one set of rules. The kind is <c>map</c>, <c>tileset</c>, <c>tilelayer</c>, <c>group</c>, <c>objectgroup</c>, <c>imagelayer</c>, <c>object</c>,
/// <c>tileoffset</c> or <c>tile</c>.
/// </summary>
internal sealed class TiledNode
{
    public TiledNode(string kind)
    {
        Kind = kind;
    }

    public string Kind { get; }

    /// <summary>The scalar properties as text: numbers in invariant form, booleans as <c>true</c> and <c>false</c> (XML keeps the <c>0</c> and <c>1</c> it was given).</summary>
    public Dictionary<string, string> Attrs { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    public List<TiledNode> Children { get; } = new List<TiledNode>();

    /// <summary>The text of a tile layer's data when it is a string: CSV or base64.</summary>
    public string? Text { get; set; }

    /// <summary>The tile ids of a tile layer's data when they are listed one by one: a JSON array or XML <c>tile</c> elements.</summary>
    public List<double>? Numbers { get; set; }

    /// <summary>The x, y pairs of a polygon object.</summary>
    public List<double>? Points { get; set; }

    public string? Get(string key) => Attrs.TryGetValue(key, out var value) ? value : null;

    public bool Flag(string key)
    {
        var value = Get(key);
        return value == "true" || value == "1";
    }

    public int Int(string key, int fallback, string what)
    {
        var text = Get(key);
        if (text is null)
        {
            return fallback;
        }

        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            throw new TiledMapException("The " + what + "'s " + key + " is '" + text + "', which is not a whole number.");
        }

        return value;
    }

    public double Number(string key, double fallback, string what)
    {
        var text = Get(key);
        if (text is null)
        {
            return fallback;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || double.IsNaN(value) || double.IsInfinity(value))
        {
            throw new TiledMapException("The " + what + "'s " + key + " is '" + text + "', which is not a number.");
        }

        return value;
    }

    public bool Bool(string key, bool fallback, string what)
    {
        var text = Get(key);
        if (text is null)
        {
            return fallback;
        }

        if (text == "true" || text == "1")
        {
            return true;
        }

        if (text == "false" || text == "0")
        {
            return false;
        }

        throw new TiledMapException("The " + what + "'s " + key + " is '" + text + "', which is neither true nor false.");
    }
}

/// <summary>Reads the JSON and XML forms of Tiled files into <see cref="TiledNode"/>s.</summary>
internal static class TiledNodeReader
{
    /// <summary>Reads a <c>.tmj</c> or <c>.tsj</c> text. <paramref name="what"/> starts the message of a syntax error, such as <c>The tiled map</c>.</summary>
    public static TiledNode ReadJson(string text, string what, string rootKind)
    {
        // The JSON reader writes "The <what> is not valid JSON ...", so it is given the words after "The".
        var value = MiniJson.Parse(text, what.StartsWith("The ", StringComparison.Ordinal) ? what.Substring(4) : what, message => new TiledMapException(message));
        if (value is not Dictionary<string, object?> root)
        {
            throw new TiledMapException(what + " is not a JSON object.");
        }

        return FromJson(root, rootKind, what);
    }

    private static TiledNode FromJson(Dictionary<string, object?> json, string kind, string what)
    {
        var node = new TiledNode(kind);
        foreach (var pair in json)
        {
            switch (pair.Value)
            {
                case string text:
                    if (pair.Key == "data")
                    {
                        node.Text = text;
                    }
                    else
                    {
                        node.Attrs[pair.Key] = text;
                    }

                    break;
                case double number:
                    node.Attrs[pair.Key] = number.ToString("R", CultureInfo.InvariantCulture);
                    break;
                case bool flag:
                    node.Attrs[pair.Key] = flag ? "true" : "false";
                    break;
                case List<object?> list:
                    ReadJsonList(node, pair.Key, list, what);
                    break;
                case Dictionary<string, object?> child:
                    if (pair.Key == "tileoffset")
                    {
                        node.Children.Add(FromJson(child, "tileoffset", what));
                    }

                    break;
            }
        }

        return node;
    }

    private static void ReadJsonList(TiledNode node, string key, List<object?> list, string what)
    {
        switch (key)
        {
            case "tilesets":
                AddJsonChildren(node, list, _ => "tileset", what);
                break;
            case "layers":
                AddJsonChildren(node, list, item => item.TryGetValue("type", out var type) && type is string name ? name : "tilelayer", what);
                break;
            case "objects":
                AddJsonChildren(node, list, _ => "object", what);
                break;
            case "tiles":
                AddJsonChildren(node, list, _ => "tile", what);
                break;
            case "data":
                node.Numbers = new List<double>(list.Count);
                foreach (var item in list)
                {
                    if (item is not double number)
                    {
                        throw new TiledMapException(what + " has tile layer data that is not a list of numbers.");
                    }

                    node.Numbers.Add(number);
                }

                break;
            case "polygon":
                node.Points = new List<double>(list.Count * 2);
                foreach (var item in list)
                {
                    if (item is not Dictionary<string, object?> point || !point.TryGetValue("x", out var x) || x is not double px || !point.TryGetValue("y", out var y) || y is not double py)
                    {
                        throw new TiledMapException(what + " has a polygon point without an x and a y.");
                    }

                    node.Points.Add(px);
                    node.Points.Add(py);
                }

                break;
            case "polyline":
                node.Attrs["polyline"] = "true";
                break;
        }
    }

    private static void AddJsonChildren(TiledNode node, List<object?> list, Func<Dictionary<string, object?>, string> kindOf, string what)
    {
        foreach (var item in list)
        {
            if (item is not Dictionary<string, object?> child)
            {
                throw new TiledMapException(what + " has a list entry that is not an object.");
            }

            node.Children.Add(FromJson(child, kindOf(child), what));
        }
    }

    /// <summary>Reads a <c>.tmx</c> or <c>.tsx</c> text whose root element must be <paramref name="rootName"/>.</summary>
    public static TiledNode ReadXml(string text, string what, string rootName)
    {
        XDocument document;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };
            using var reader = XmlReader.Create(new StringReader(text), settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException exception)
        {
            throw new TiledMapException(what + " is not valid XML at line " + exception.LineNumber.ToString(CultureInfo.InvariantCulture) + ": " + exception.Message);
        }

        var root = document.Root;
        if (root is null || root.Name.LocalName != rootName)
        {
            throw new TiledMapException(what + " is not a Tiled " + rootName + " file: its root element is <" + (root?.Name.LocalName ?? "missing") + ">.");
        }

        return FromXml(root, what);
    }

    private static TiledNode FromXml(XElement element, string what)
    {
        var name = element.Name.LocalName;
        var node = new TiledNode(name == "layer" ? "tilelayer" : name);
        foreach (var attribute in element.Attributes())
        {
            node.Attrs[attribute.Name.LocalName] = attribute.Value;
        }

        foreach (var child in element.Elements())
        {
            var childName = child.Name.LocalName;
            switch (childName)
            {
                case "tileset":
                case "layer":
                case "group":
                case "objectgroup":
                case "imagelayer":
                case "object":
                case "tileoffset":
                case "tile":
                    node.Children.Add(FromXml(child, what));
                    break;
                case "image":
                    node.Attrs["image"] = (string?)child.Attribute("source") ?? string.Empty;
                    CopyAttribute(child, "width", node, "imagewidth");
                    CopyAttribute(child, "height", node, "imageheight");
                    break;
                case "data":
                    CopyAttribute(child, "encoding", node, "encoding");
                    CopyAttribute(child, "compression", node, "compression");
                    var tiles = new List<double>();
                    foreach (var tile in child.Elements("tile"))
                    {
                        tiles.Add(double.TryParse((string?)tile.Attribute("gid"), NumberStyles.Float, CultureInfo.InvariantCulture, out var gid) ? gid : 0);
                    }

                    if (tiles.Count > 0)
                    {
                        node.Numbers = tiles;
                    }
                    else
                    {
                        node.Text = child.Value;
                    }

                    break;
                case "polygon":
                    node.Points = ReadXmlPoints((string?)child.Attribute("points") ?? string.Empty, what);
                    break;
                case "polyline":
                case "ellipse":
                case "point":
                    node.Attrs[childName] = "true";
                    break;
            }
        }

        return node;
    }

    private static void CopyAttribute(XElement from, string name, TiledNode to, string toName)
    {
        var value = (string?)from.Attribute(name);
        if (value is not null)
        {
            to.Attrs[toName] = value;
        }
    }

    private static List<double> ReadXmlPoints(string text, string what)
    {
        var points = new List<double>();
        foreach (var pair in text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split(',');
            if (parts.Length != 2
                || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            {
                throw new TiledMapException(what + " has a polygon point '" + pair + "' that is not written x,y.");
            }

            points.Add(x);
            points.Add(y);
        }

        return points;
    }
}
