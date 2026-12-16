using DotNetGE.Ecs;
using DotNetGE.Gui.Layout;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Gui.Cases;

/// <summary>
/// The retained GUI as Entities (ADR 0012): nodes are Entities with small Components, laid out by a System into screen-space rectangles in logical units, origin top-left, Y down.
/// The expected rectangles are worked out by hand from the CSS flexbox rules the layout engine follows.
/// </summary>
public static class GuiTreeCases
{
    private static LayoutStyle Column(float? height = null, float grow = 0f)
    {
        var style = LayoutStyle.Default;
        style.FlexDirection = FlexDirection.Column;
        style.FlexGrow = grow;
        if (height is { } h)
        {
            style.Height = Length.Px(h);
        }

        return style;
    }

    private static void AssertRect(World world, Entity node, float x, float y, float width, float height)
    {
        var rect = world.Get<GuiRect>(node);
        Assert.Near(x, rect.X, 0.001f, "x");
        Assert.Near(y, rect.Y, 0.001f, "y");
        Assert.Near(width, rect.Width, 0.001f, "width");
        Assert.Near(height, rect.Height, 0.001f, "height");
    }

    [Case]
    public static void A_tree_of_Entities_is_laid_out_into_screen_space_rectangles()
    {
        using var world = new World();
        var root = GuiNodes.CreateRoot(world, 200f, 100f, Column());
        var header = GuiNodes.Create(world, root, GuiRole.Container, Column(height: 30f));
        var body = GuiNodes.Create(world, root, GuiRole.Container, Column(grow: 1f));
        var inner = GuiNodes.Create(world, body, GuiRole.Container, Column(height: 10f));

        GuiLayoutPass.Compute(world, 1280f, 720f);

        AssertRect(world, root, 0f, 0f, 200f, 100f);
        AssertRect(world, header, 0f, 0f, 200f, 30f);
        AssertRect(world, body, 0f, 30f, 200f, 70f);
        AssertRect(world, inner, 0f, 30f, 200f, 10f); // screen space: the rectangle is not relative to the parent
    }

    [Case]
    public static void A_Root_without_a_size_fills_the_Surface_and_the_author_scale_multiplies_logical_units()
    {
        using var world = new World();
        var root = GuiNodes.CreateRoot(world, 0f, 0f, Column());
        var child = GuiNodes.Create(world, root, GuiRole.Container, Column(grow: 1f));
        var scaled = GuiNodes.CreateRoot(world, 0f, 0f, Column(), scale: 2f);

        GuiLayoutPass.Compute(world, 1280f, 720f);

        AssertRect(world, root, 0f, 0f, 1280f, 720f);
        AssertRect(world, child, 0f, 0f, 1280f, 720f);
        AssertRect(world, scaled, 0f, 0f, 640f, 360f);
    }

    [Case]
    public static void Siblings_are_laid_out_in_Sibling_order_and_a_hidden_node_takes_no_space()
    {
        using var world = new World();
        var root = GuiNodes.CreateRoot(world, 100f, 100f, Column());
        var second = GuiNodes.Create(world, root, GuiRole.Container, Column(height: 20f), sibling: 2);
        var first = GuiNodes.Create(world, root, GuiRole.Container, Column(height: 10f), sibling: 1);
        var hidden = GuiNodes.Create(world, root, GuiRole.Container, Column(height: 50f), sibling: 0);
        GuiNodes.SetVisible(world, hidden, false);

        GuiLayoutPass.Compute(world, 1280f, 720f);

        AssertRect(world, first, 0f, 0f, 100f, 10f);
        AssertRect(world, second, 0f, 10f, 100f, 20f);
        Assert.True(world.Get<GuiRect>(hidden).Width == 0f && world.Get<GuiRect>(hidden).Height == 0f, "a hidden node has an empty rectangle");
    }
}
