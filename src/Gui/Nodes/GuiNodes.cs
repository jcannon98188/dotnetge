using System;
using DotNetGE.Ecs;
using DotNetGE.Gui.Layout;

namespace DotNetGE.Gui;

/// <summary>Helpers that make and change GUI nodes. A node is an Entity, so an author may also add the Components by hand or in a Scene; these keep the required set together.</summary>
[UnstableApi]
public static class GuiNodes
{
    /// <summary>
    /// Makes a GUI Root: an Entity with a <see cref="GuiRoot"/>, a <see cref="GuiNode"/>, a <see cref="GuiBox"/> and the Components layout and routing write.
    /// </summary>
    /// <param name="world">The World.</param>
    /// <param name="width">The width in logical units, or 0 to fill the Surface.</param>
    /// <param name="height">The height in logical units, or 0 to fill the Surface.</param>
    /// <param name="style">How the root lays out its children.</param>
    /// <param name="scale">The author scale; 0 or 1 for none.</param>
    /// <param name="order">The draw order of the root.</param>
    public static Entity CreateRoot(World world, float width, float height, in LayoutStyle style, float scale = 1f, int order = 0)
    {
        ArgumentNullException.ThrowIfNull(world);
        var root = world.Create();
        world.Add(root, new GuiRoot { Width = width, Height = height, Scale = scale, Order = order });
        AddCommon(world, root, default, GuiRole.Container, style, 0);
        return root;
    }

    /// <summary>
    /// Makes a child node of <paramref name="parent"/> (a GUI Root or another node). A Toggle, Slider or Progress Bar also gets a <see cref="GuiValue"/> (0 to 1, at 0) and a Scroll Area a <see cref="GuiScroll"/>;
    /// set them through <c>World.Get</c>.
    /// </summary>
    /// <param name="world">The World.</param>
    /// <param name="parent">The parent node.</param>
    /// <param name="role">What the node is.</param>
    /// <param name="style">The node's layout style.</param>
    /// <param name="sibling">Its place among its siblings; ties go by creation order.</param>
    /// <param name="id">The author id Events carry.</param>
    public static Entity Create(World world, Entity parent, GuiRole role, in LayoutStyle style, int sibling = 0, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!world.IsAlive(parent) || !world.Has<GuiNode>(parent))
        {
            throw new ArgumentException("The parent must be a live GUI node.", nameof(parent));
        }

        var node = world.Create();
        AddCommon(world, node, parent, role, style, sibling);
        world.Get<GuiNode>(node).Id = id;
        switch (role)
        {
            case GuiRole.Toggle:
            case GuiRole.Slider:
            case GuiRole.ProgressBar:
                world.Add(node, new GuiValue { Min = 0f, Max = 1f });
                break;
            case GuiRole.ScrollArea:
                world.Add(node, default(GuiScroll));
                break;
        }

        return node;
    }

    /// <summary>Shows or hides a node and its subtree. A hidden node takes no space, draws nothing and takes no input.</summary>
    public static void SetVisible(World world, Entity node, bool visible)
    {
        ArgumentNullException.ThrowIfNull(world);
        ref var data = ref world.Get<GuiNode>(node);
        data.Flags = visible ? data.Flags & ~GuiNodeFlags.Hidden : data.Flags | GuiNodeFlags.Hidden;
    }

    /// <summary>Enables or disables a node: a disabled node shows its disabled look and takes no input.</summary>
    public static void SetEnabled(World world, Entity node, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(world);
        ref var data = ref world.Get<GuiNode>(node);
        data.Flags = enabled ? data.Flags & ~GuiNodeFlags.Disabled : data.Flags | GuiNodeFlags.Disabled;
    }

    private static void AddCommon(World world, Entity node, Entity parent, GuiRole role, in LayoutStyle style, int sibling)
    {
        world.Add(node, new GuiNode { Parent = parent, Role = role, Sibling = sibling });
        world.Add(node, new GuiBox { Style = style });
        world.Add(node, default(GuiRect));
        world.Add(node, default(GuiState));
        world.Add(node, default(GuiLook));
    }
}
