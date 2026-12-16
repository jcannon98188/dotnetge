using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DotNetGE.Assets;
using DotNetGE.Graphics;
using DotNetGE.Rhi;
using DotNetGE.Systems;

namespace DotNetGE.Gui.Renderer;

/// <summary>
/// The GUI Renderer as an ordinary Render System (ADR 0012). It reads the GUI trees of the World, makes the draw-command list with <see cref="GuiDrawList"/> and has the <see cref="GuiRenderer"/> draw it
/// into the target, over what the 2D and 3D Renderers drew there: a Game orders it after theirs with <see cref="Create"/>'s <c>after</c> names.
/// </summary>
[UnstableApi]
public static class GuiSystems
{
    /// <summary>The name of the System <see cref="Create"/> returns.</summary>
    public const string DrawSystemName = "DotNetGE.Gui.Renderer.DrawGui";

    /// <summary>
    /// Makes the Render System. <paramref name="target"/> gives the texture to draw into and the Surface's display scale, or <c>null</c> when there is none this frame (a minimized window), in which case
    /// nothing is drawn. The System is Exclusive: it records into the Device, which one System at a time may use.
    /// </summary>
    /// <param name="renderer">The renderer.</param>
    /// <param name="themes">The Themes of the <see cref="GuiService"/>.</param>
    /// <param name="assets">Where the sprites of image nodes are loaded.</param>
    /// <param name="target">The target and the display scale.</param>
    /// <param name="after">The names of Systems this one must run after, normally the 2D and 3D Renderers' draw Systems.</param>
    /// <param name="commandSources">Producers of further draw commands, such as the Debug UI, asked in order after the GUI's own commands are made and drawn over them in the same pass.</param>
    public static IReadOnlyList<SystemDescriptor> Create(
        GuiRenderer renderer,
        GuiThemeSet themes,
        AssetService assets,
        Func<(GuiRenderTarget Target, float DisplayScale)?> target,
        IReadOnlyList<string>? after = null,
        IReadOnlyList<IGuiCommandSource>? commandSources = null)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(target);
        return CreateSystems(renderer, themes, assets, target, () => renderer.Device.CreateCommandEncoder("gui"), encoder => renderer.Device.Queue.Submit(encoder), after, commandSources);
    }

    /// <summary>
    /// Makes the Render System over the Graphics Service (ADR 0008): it draws into the Service's backbuffer at the Surface's display scale, or draws nothing in a Frame that has none (a minimised window), and records
    /// into a Command Encoder the Service hands out and submits, in System order, at the end of the Render Phase. The Renderer must have been made on the Service's Device, with the Service's
    /// <see cref="GraphicsService.BackbufferFormat"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The Renderer is on another Device than the Service, or draws into targets of another format than the Service's backbuffer.</exception>
    public static IReadOnlyList<SystemDescriptor> Create(
        GuiRenderer renderer,
        GuiThemeSet themes,
        AssetService assets,
        GraphicsService graphics,
        IReadOnlyList<string>? after = null,
        IReadOnlyList<IGuiCommandSource>? commandSources = null)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(graphics);
        if (renderer.Device != graphics.Device)
        {
            throw new ArgumentException("The Renderer draws on another Device than the Graphics Service.", nameof(renderer));
        }

        if (renderer.TargetFormat != graphics.BackbufferFormat)
        {
            throw new ArgumentException($"The Renderer draws into {renderer.TargetFormat} targets and the Graphics Service's backbuffer is {graphics.BackbufferFormat}.", nameof(renderer));
        }

        return CreateSystems(
            renderer,
            themes,
            assets,
            () => graphics.HasBackbuffer ? (new GuiRenderTarget(graphics.Backbuffer, graphics.BackbufferWidth, graphics.BackbufferHeight), graphics.Request.Surface.DisplayScale) : null,
            () => graphics.CreateCommandEncoder("gui"),
            _ =>
            {
            },
            after,
            commandSources);
    }

    private static IReadOnlyList<SystemDescriptor> CreateSystems(
        GuiRenderer renderer,
        GuiThemeSet themes,
        AssetService assets,
        Func<(GuiRenderTarget Target, float DisplayScale)?> target,
        Func<CommandEncoder> beginEncoder,
        Action<CommandEncoder> submit,
        IReadOnlyList<string>? after,
        IReadOnlyList<IGuiCommandSource>? commandSources)
    {
        ArgumentNullException.ThrowIfNull(themes);
        ArgumentNullException.ThrowIfNull(assets);
        var commands = new List<GuiDrawCommand>();
        return
        [
            new SystemDescriptor(
                DrawSystemName,
                Phase.Render,
                (world, _) =>
                {
                    if (target() is not { } drawInto)
                    {
                        return;
                    }

                    commands.Clear();
                    GuiDrawList.Build(world, themes, drawInto.DisplayScale, commands);
                    if (commandSources is not null)
                    {
                        foreach (var source in commandSources)
                        {
                            source.Append(world, drawInto.DisplayScale, commands);
                        }
                    }

                    var encoder = beginEncoder();
                    renderer.Record(encoder, drawInto.Target, CollectionsMarshal.AsSpan(commands), world, assets);
                    encoder.Finish();
                    submit(encoder);
                },
                reads: [GuiNode.Descriptor, GuiBox.Descriptor, GuiRoot.Descriptor, GuiRect.Descriptor, GuiState.Descriptor, GuiLook.Descriptor, GuiTransform.Descriptor, GuiText.Descriptor, GuiImage.Descriptor, GuiValue.Descriptor, GuiScroll.Descriptor],
                isExclusive: true,
                after: after),
        ];
    }
}
