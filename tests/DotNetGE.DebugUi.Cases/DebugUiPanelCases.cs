using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using DotNetGE.DebugUi;
using DotNetGE.Ecs;
using DotNetGE.Gui.Renderer;
using DotNetGE.Testing.Cases;

namespace DotNetGE.DebugUi.Cases;

/// <summary>
/// The panels the engine ships (ADR 0012): the Frame time panel, the World inspector and the Entity browser, read through the text and the rectangles they draw. The Entity browser's selection and paging are
/// driven the way a developer does it, by clicking its buttons in a running Game. Its rows are: 0 the page line, 1 Previous, 2 Next, then one button for each Entity of the page.
/// </summary>
public static class DebugUiPanelCases
{
    private const int Previous = 1;
    private const int Next = 2;
    private const int FirstEntity = 3;

    [Case]
    public static void The_Frame_time_panel_shows_the_last_the_average_and_the_slowest_Frame_and_a_bar_for_each()
    {
        var ui = new DebugUiService { Font = 7, Visible = true };
        ui.AddDefaultPanels();
        ui.Record(TimeSpan.FromMilliseconds(10));
        ui.Record(TimeSpan.FromMilliseconds(20));
        ui.Record(TimeSpan.FromMilliseconds(40));

        var commands = DebugUiWindowCases.Draw(ui, 1f);

        var texts = Texts(commands);
        Assert.SequenceEqual(new[] { "- Frame time", "Frame: 40.0 ms", "FPS: 25", "Avg: 23.3 ms", "Max: 40.0 ms" }, texts.GetRange(0, 5));
        Assert.Equal(new GuiPixelRect(8, 8, 220, 20 + 6 + 64 + 40 + 6), commands[0].Bounds);
        Assert.Equal(new GuiPixelRect(14, 98, 208, 40), commands[7].Bounds);
        var width = 208f / 3f;
        Assert.Equal(new GuiPixelRect(14, 128, width, 10), commands[8].Bounds, "10 of 40");
        Assert.Equal(new GuiPixelRect(14 + width, 118, width, 20), commands[9].Bounds, "20 of 40");
        Assert.Equal(new GuiPixelRect(14 + (2 * width), 98, width, 40), commands[10].Bounds, "40 of 40");
    }

    [Case]
    public static void The_Frame_time_panel_with_no_Frames_says_so()
    {
        var ui = new DebugUiService { Font = 7, Visible = true };
        ui.AddDefaultPanels();

        var texts = Texts(DebugUiWindowCases.Draw(ui, 1f));

        Assert.Equal("No frames yet", texts[1]);
    }

    [Case]
    public static void The_World_inspector_counts_the_Entities_and_lists_each_archetype_with_its_Components()
    {
        var (rig, _) = Populated();
        using var _ = rig;

        var texts = PanelTexts(rig, "- World");

        Assert.Equal("Entities: 3", texts[1]);
        Assert.Equal("Texts: 1", texts[3]);
        var sections = texts.FindAll(t => t.StartsWith('#'));
        Assert.Equal(2, sections.Count, "one section for each archetype that has Entities; the ones passed through are not listed");
        Assert.True(sections.Contains("#" + ArchetypeOf(rig.World, "Pos", "Vel") + ": 2 entities in 1 chunks"), "the Pos and Vel archetype has two Entities");
        Assert.True(sections.Contains("#" + ArchetypeOf(rig.World, "Link", "Mark", "Pos") + ": 1 entities in 1 chunks"), "the Link, Mark and Pos archetype has one");
        Assert.True(texts.Contains("Pos, Vel"), "the Components are named without their namespace, in name order");
        Assert.True(texts.Contains("Link, Mark, Pos"));
    }

    [Case]
    public static void The_Entity_browser_lists_the_Entities_with_a_button_each_and_nothing_selected()
    {
        var (rig, entities) = Populated();
        using var _ = rig;

        var texts = PanelTexts(rig, "- Entities");

        Assert.SequenceEqual(new[] { "- Entities", "Page 1/1, 3 entities", "< Previous", "Next >", Name(entities[0]), Name(entities[1]), Name(entities[2]) }, texts);
    }

    [Case]
    public static void Clicking_an_Entity_selects_it_and_shows_its_Components_field_by_field()
    {
        var (rig, entities) = Populated();
        using var _ = rig;

        ClickRow(rig, "entities", FirstEntity);

        Assert.Equal(entities[0], rig.Ui.SelectedEntity);
        var texts = PanelTexts(rig, "- Entities");
        var start = texts.IndexOf("Selected " + Name(entities[0]));
        Assert.SequenceEqual(new[] { "Selected " + Name(entities[0]), "Pos", "X: 3", "Y: -4", "Vel", "Dx: 0.5" }, texts.GetRange(start, texts.Count - start));
        Assert.NotEqual(BodyOf(rig, Name(entities[1])), BodyOf(rig, Name(entities[0])), "the selected Entity's button is told apart");
    }

    [Case]
    public static void An_Entity_that_holds_an_Entity_a_text_a_flag_and_a_tag_shows_each_the_way_it_reads()
    {
        var (rig, entities) = Populated();
        using var _ = rig;

        ClickRow(rig, "entities", FirstEntity + 2);

        var texts = PanelTexts(rig, "- Entities");
        var start = texts.IndexOf("Selected " + Name(entities[2]));
        Assert.SequenceEqual(
            new[] { "Selected " + Name(entities[2]), "Link", "Target: " + Name(entities[0]), "Label: \"a label\"", "Flag: true", "Mark (tag)", "Pos", "X: 700", "Y: 9" },
            texts.GetRange(start, texts.Count - start));
    }

    [Case]
    public static void A_long_text_is_cut_and_a_handle_the_store_does_not_hold_or_no_Entity_is_said_so()
    {
        var (rig, entities) = Populated();
        using var _ = rig;
        var entity = rig.World.Create();
        rig.World.Add(entity, new Link { Target = default, Label = rig.World.Text.Create("0123456789012345678901234567890123456789"), Flag = false });
        rig.World.Add(entities[1], new Link { Label = new TextHandle(0x7777_0000_0001ul) });

        rig.Ui.SelectedEntity = entity;
        rig.Step();
        var longText = PanelTexts(rig, "- Entities");
        Assert.True(longText.Contains("Label: \"012345678901234567890123...\""), "a text is cut at 24 characters");
        Assert.True(longText.Contains("Target: none"), "the null Entity is none");
        Assert.True(longText.Contains("Flag: false"));

        rig.Ui.SelectedEntity = entities[1];
        rig.Step();
        Assert.True(PanelTexts(rig, "- Entities").Contains("Label: (missing)"), "a handle the World's Text Store does not hold is missing");
    }

    [Case]
    public static void An_Entity_that_is_gone_is_no_longer_shown_as_selected()
    {
        var (rig, entities) = Populated();
        using var _ = rig;
        ClickRow(rig, "entities", FirstEntity);
        Assert.True(PanelTexts(rig, "- Entities").Exists(t => t.StartsWith("Selected ", StringComparison.Ordinal)));

        rig.World.Destroy(entities[0]);
        rig.Step();

        var texts = PanelTexts(rig, "- Entities");
        Assert.False(texts.Exists(t => t.StartsWith("Selected ", StringComparison.Ordinal)), "a destroyed Entity has no Components to show");
        Assert.Equal("Page 1/1, 2 entities", texts[1]);
    }

    [Case]
    public static void The_Entity_browser_pages_through_a_large_World_eight_Entities_at_a_time()
    {
        using var rig = new DebugRig(ui => ui.AddDefaultPanels());
        var all = Spawn(rig, 10);
        rig.Ui.Visible = true;
        rig.Step();
        var first = PanelTexts(rig, "- Entities");
        Assert.Equal("Page 1/2, 10 entities", first[1]);
        Assert.Equal(4 + 8, first.Count);
        Assert.Equal(Name(all[7]), first[^1]);

        ClickRow(rig, "entities", Next);
        var second = PanelTexts(rig, "- Entities");
        Assert.Equal("Page 2/2, 10 entities", second[1]);
        Assert.SequenceEqual(new[] { Name(all[8]), Name(all[9]) }, second.GetRange(4, 2));
        Assert.Equal(6, second.Count);

        ClickRow(rig, "entities", Next);
        Assert.Equal("Page 2/2, 10 entities", PanelTexts(rig, "- Entities")[1], "there is no page after the last");

        ClickRow(rig, "entities", Previous);
        Assert.Equal("Page 1/2, 10 entities", PanelTexts(rig, "- Entities")[1]);
        ClickRow(rig, "entities", Previous);
        Assert.Equal("Page 1/2, 10 entities", PanelTexts(rig, "- Entities")[1], "nor before the first");
    }

    [Case]
    public static void A_page_that_no_longer_exists_after_Entities_are_destroyed_falls_back_to_the_last()
    {
        using var rig = new DebugRig(ui => ui.AddDefaultPanels());
        var all = Spawn(rig, 10);
        rig.Ui.Visible = true;
        rig.Step();
        ClickRow(rig, "entities", Next);
        Assert.Equal("Page 2/2, 10 entities", PanelTexts(rig, "- Entities")[1]);

        rig.World.Destroy(all[9]);
        rig.World.Destroy(all[8]);
        rig.World.Destroy(all[7]);
        rig.Step();

        Assert.Equal("Page 1/1, 7 entities", PanelTexts(rig, "- Entities")[1]);
    }

    private static List<Entity> Spawn(DebugRig rig, int count)
    {
        var all = new List<Entity>();
        for (var i = 0; i < count; i++)
        {
            var entity = rig.World.Create();
            rig.World.Add(entity, new Pos { X = i });
            all.Add(entity);
        }

        return all;
    }

    private static (DebugRig Rig, Entity[] Entities) Populated()
    {
        var rig = new DebugRig(ui => ui.AddDefaultPanels());
        var world = rig.World;
        var first = world.Create();
        world.Add(first, new Pos { X = 3, Y = -4 });
        world.Add(first, new Vel { Dx = 0.5f });
        var second = world.Create();
        world.Add(second, new Pos { X = 1, Y = 1 });
        world.Add(second, new Vel { Dx = 2f });
        var third = world.Create();
        world.Add(third, new Pos { X = 700, Y = 9 });
        world.Add(third, new Link { Target = first, Label = world.Text.Create("a label"), Flag = true });
        world.Add<Mark>(third);
        rig.Ui.Visible = true;
        rig.Step();
        return (rig, [first, second, third]);
    }

    private static string Name(Entity entity) => "#" + entity.Index.ToString(CultureInfo.InvariantCulture) + " v" + entity.Generation.ToString(CultureInfo.InvariantCulture);

    private static List<string> Texts(List<GuiDrawCommand> commands)
    {
        var texts = new List<string>();
        foreach (var command in commands)
        {
            if (command.Kind == GuiDrawKind.Text)
            {
                texts.Add(command.Literal!.Text);
            }
        }

        return texts;
    }

    /// <summary>The text of the last Frame from the title <paramref name="title"/> of a window to the end of it (the World and the Entity browser are the last windows).</summary>
    private static List<string> PanelTexts(DebugRig rig, string title)
    {
        var texts = rig.Texts();
        var start = texts.IndexOf(title);
        var end = title == "- World" ? texts.IndexOf("- Entities") : texts.Count;
        return texts.GetRange(start, end - start);
    }

    /// <summary>The colour of the body drawn just before the text <paramref name="text"/>, which is how a button is drawn.</summary>
    private static Vector4 BodyOf(DebugRig rig, string text)
    {
        for (var i = 1; i < rig.Commands.Count; i++)
        {
            if (rig.Commands[i].Kind == GuiDrawKind.Text && rig.Commands[i].Literal!.Text == text)
            {
                return rig.Commands[i - 1].Color;
            }
        }

        throw new InvalidOperationException("No text " + text);
    }

    /// <summary>
    /// Clicks the button at <paramref name="row"/> of the panel's window. The Frame of the click acts on it, so what the panel drew before it asked is one Frame behind, as in any immediate-mode UI; one more Frame
    /// shows the result.
    /// </summary>
    private static void ClickRow(DebugRig rig, string panel, int row)
    {
        var bounds = rig.Ui.WindowBounds(panel);
        rig.Click((int)bounds.X + 40, (int)(bounds.Y + 26 + (16 * row) + 8), 5);
        rig.Step();
    }

    private static int ArchetypeOf(World world, params string[] names)
    {
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (archetype.EntityCount == 0 || archetype.Types.Length != names.Length)
            {
                continue;
            }

            var found = new List<string>();
            foreach (var type in archetype.Types)
            {
                found.Add(type.Name[(type.Name.LastIndexOf('.') + 1)..]);
            }

            found.Sort(StringComparer.Ordinal);
            if (found.ToArray().AsSpan().SequenceEqual(names))
            {
                return archetype.Id;
            }
        }

        throw new InvalidOperationException("No such archetype.");
    }
}
