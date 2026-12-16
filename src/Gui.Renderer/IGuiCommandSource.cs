using System.Collections.Generic;
using DotNetGE.Ecs;

namespace DotNetGE.Gui.Renderer;

/// <summary>
/// A producer of draw commands that is drawn with the GUI (ADR 0012): the Debug UI is one. Both layers are drawn from one list of <see cref="GuiDrawCommand"/>s in screen space, so
/// <see cref="GuiSystems.Create"/> asks each source, after the GUI's own commands are made, to append its own; later commands are drawn over earlier ones.
/// </summary>
[UnstableApi]
public interface IGuiCommandSource
{
    /// <summary>Appends this source's commands for a frame to <paramref name="commands"/>, which already holds what came before.</summary>
    /// <param name="world">The World being drawn.</param>
    /// <param name="displayScale">The display scale of the target: how many physical pixels one logical unit is.</param>
    /// <param name="commands">The list to append to, in physical pixels of the target.</param>
    void Append(World world, float displayScale, List<GuiDrawCommand> commands);
}
