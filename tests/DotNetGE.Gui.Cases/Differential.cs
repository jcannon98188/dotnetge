using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DotNetGE.Gui.Layout;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Gui.Cases;

/// <summary>
/// Compares the layout engine with recorded headless-Chromium output (ADR 0012, ADR 0020). Each recorded root is rebuilt as a
/// <see cref="LayoutTree"/> under the page chain of Yoga's gentest (the viewport, a zero-sized absolute container, the absolute root) and every
/// border box is compared with the recording within the named tolerance. A root listed in <c>deviations.json</c> must still differ, so a stale entry fails.
/// </summary>
internal static class Differential
{
    private const int MaxReported = 12;

    public static void Run(string fixture)
    {
        var tolerance = (float)OracleRecordings.Tolerance("layout-px");
        var deviations = LoadDeviations();
        var failures = new List<string>();
        var compared = 0;
        var deviated = 0;
        var skipped = 0;
        using var page = OracleRecordings.LoadPage(fixture);
        foreach (var root in page.RootElement.GetProperty("roots").EnumerateArray())
        {
            var id = root.GetProperty("id").GetString()!;
            if (root.GetProperty("skipped").ValueKind != JsonValueKind.Null)
            {
                skipped++;
                continue;
            }

            var key = fixture + "/" + id;
            var rtl = id.StartsWith("rtl:", StringComparison.Ordinal);
            var mismatch = Layout(root.GetProperty("tree"), rtl, tolerance);
            if (deviations.Contains(key))
            {
                deviated++;
                if (mismatch is null)
                {
                    failures.Add(key + ": listed in deviations.json but now matches Chromium; remove the entry.");
                }

                continue;
            }

            compared++;
            if (mismatch is not null)
            {
                failures.Add(key + ": " + mismatch);
            }
        }

        if (failures.Count > 0)
        {
            var text = new StringBuilder();
            text.Append(CultureInfo.InvariantCulture, $"{fixture}: {failures.Count} of {compared + deviated} roots differ from the Oracle ({skipped} skipped for text).");
            for (var i = 0; i < Math.Min(MaxReported, failures.Count); i++)
            {
                text.Append('\n').Append(failures[i]);
            }

            Assert.Fail(text.ToString());
        }
    }

    /// <summary>Counts the roots the recordings skip because they hold text.</summary>
    public static int CountTextSkipped(IEnumerable<string> fixtures)
    {
        var n = 0;
        foreach (var fixture in fixtures)
        {
            using var page = OracleRecordings.LoadPage(fixture);
            foreach (var root in page.RootElement.GetProperty("roots").EnumerateArray())
            {
                if (root.GetProperty("skipped").ValueKind != JsonValueKind.Null)
                {
                    n++;
                }
            }
        }

        return n;
    }

    private static HashSet<string> LoadDeviations()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(OracleRecordings.ReadText("deviations.json"));
        foreach (var d in doc.RootElement.GetProperty("deviations").EnumerateArray())
        {
            set.Add(d.GetProperty("root").GetString()!);
        }

        return set;
    }

    private static string? Layout(JsonElement tree, bool rtl, float tolerance)
    {
        var t = new LayoutTree();
        var body = t.CreateNode();
        var bodyStyle = CssStyle.Template();
        bodyStyle.Width = Length.Px(800);
        bodyStyle.Height = Length.Px(600);
        t.SetStyle(body, bodyStyle);
        var container = t.CreateNode();
        var containerStyle = CssStyle.Template();
        containerStyle.Position = LayoutPosition.Absolute;
        t.SetStyle(container, containerStyle);
        var rootId = Build(t, tree, true, rtl);
        t.AppendChild(container, rootId);
        t.AppendChild(body, container);
        t.Compute(body, 800, 600);
        return Compare(t, rootId, tree, "root", false, tolerance);
    }

    private static int Build(LayoutTree t, JsonElement node, bool isRoot, bool rtl)
    {
        var id = t.CreateNode();
        var s = CssStyle.Template();
        if (isRoot)
        {
            s.Position = LayoutPosition.Absolute;
            s.Direction = rtl ? LayoutDirection.Rtl : LayoutDirection.Ltr;
        }

        foreach (var p in node.GetProperty("s").EnumerateObject())
        {
            CssStyle.Apply(ref s, p.Name, p.Value.GetString()!, rtl);
        }

        t.SetStyle(id, s);
        foreach (var child in node.GetProperty("c").EnumerateArray())
        {
            t.AppendChild(id, Build(t, child, false, rtl));
        }

        return id;
    }

    private static string? Compare(LayoutTree t, int id, JsonElement node, string path, bool zero, float tolerance)
    {
        var style = node.GetProperty("s");
        var none = zero || (style.TryGetProperty("display", out var d) && d.GetString() == "none");
        var r = node.GetProperty("r");
        if (r.ValueKind != JsonValueKind.Null)
        {
            var actual = t.GetRect(id);
            var ex = none ? 0 : r[0].GetSingle();
            var ey = none ? 0 : r[1].GetSingle();
            var ew = none ? 0 : r[2].GetSingle();
            var eh = none ? 0 : r[3].GetSingle();
            if (Math.Abs(actual.X - ex) > tolerance || Math.Abs(actual.Y - ey) > tolerance
                || Math.Abs(actual.Width - ew) > tolerance || Math.Abs(actual.Height - eh) > tolerance)
            {
                return FormattableString.Invariant($"{path} expected [{ex}, {ey}, {ew}, {eh}] but was {actual}");
            }
        }

        var count = node.GetProperty("c").GetArrayLength();
        if (t.GetChildCount(id) != count)
        {
            return path + " has a different number of children.";
        }

        var i = 0;
        foreach (var child in node.GetProperty("c").EnumerateArray())
        {
            var m = Compare(t, t.GetChild(id, i), child, path + ".c[" + i.ToString(CultureInfo.InvariantCulture) + "]", none, tolerance);
            if (m is not null)
            {
                return m;
            }

            i++;
        }

        return null;
    }
}
