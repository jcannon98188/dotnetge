using System;
using System.Collections.Generic;
using System.IO;
using DotNetGE.EngineShaders;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Gui;
using DotNetGE.Gui.Renderer;
using DotNetGE.Hosting;
using DotNetGE.Renderer2D;
using DotNetGE.Renderer3D;
using DotNetGE.Rhi;
using DotNetGE.Rhi.D3D12;
using DotNetGE.Rhi.Vulkan;
using DotNetGE.Systems;
using DotNetGE.Transforms;

namespace DotNetGE.Tools.DevLauncher;

/// <summary>The Backend the dev launcher draws with. Vulkan is the default on every desktop platform; Direct3D 12 is opt-in on Windows (<c>--backend d3d12</c>) until its gates pass in CI (ADR 0009).</summary>
internal enum RenderBackendKind
{
    Vulkan,
    D3D12,
}

/// <summary>
/// The engine's rendering for a Game run by the dev launcher (ADR 0008, ADR 0010, ADR 0012): the Vulkan or Direct3D 12 Backend, the Graphics Service that owns the Device and presents to the window the Platform Layer opened, the
/// 2D, 3D and GUI Renderers made from the shaders the engine was built with (<see cref="EngineShaderModules"/>, so the Game supplies none), and the Render Systems that draw the Game's World into the Service's
/// backbuffer, in that order. The Service is a Service of the Game, so the Game's Frames begin and end the presentation (<see cref="IRenderBoundary"/>); resizing or minimising the window is the Service's to recover from.
/// </summary>
internal sealed class EngineRendering : IDisposable
{
    private readonly IBackend _backend;
    private readonly SpriteRenderer _sprites;
    private readonly MeshRenderer _meshes;
    private readonly GuiRenderer _gui;
    private bool _disposed;

    private EngineRendering(IBackend backend, GraphicsService graphics, GuiService guiService, SpriteRenderer sprites, MeshRenderer meshes, GuiRenderer gui, IReadOnlyList<SystemDescriptor> systems)
    {
        _backend = backend;
        Graphics = graphics;
        Gui = guiService;
        _sprites = sprites;
        _meshes = meshes;
        _gui = gui;
        Systems = systems;
    }

    /// <summary>The Graphics Service, also in the Game's Services.</summary>
    public GraphicsService Graphics { get; }

    /// <summary>The GUI Service the Game's GUI trees are routed and laid out by, also in the Game's Services.</summary>
    public GuiService Gui { get; }

    /// <summary>The Backend, for what the Device does not say (the Frames the GPU has finished).</summary>
    public IBackend Backend => _backend;

    /// <summary>The Systems to run beside the module's: the Transform Systems, the GUI's own Systems and the Render Systems of the 3D, 2D and GUI Renderers.</summary>
    public IReadOnlyList<SystemDescriptor> Systems { get; }

    /// <summary>
    /// Makes the rendering for <paramref name="game"/>, or null when this machine has no adapter for <paramref name="kind"/> or the Backend cannot start (the reason goes to <paramref name="report"/>), in which case
    /// the Game runs without drawing. The Game must have an Asset Service, which the sprites, meshes and images of its World are loaded through.
    /// </summary>
    /// <param name="game">The Game; the Graphics Service and the GUI Service are added to its Services.</param>
    /// <param name="fontPath">A font file the GUI draws its text with, or null for none (text is then not drawn).</param>
    /// <param name="report">Where a note for the developer goes.</param>
    /// <param name="kind">The Backend to draw with.</param>
    /// <param name="validation">Asks the Backend for its validation layer (the Khronos layer, the Direct3D 12 debug layer); a layer that is not installed is ignored.</param>
    public static EngineRendering? TryCreate(Game game, string? fontPath, Action<string> report, RenderBackendKind kind = RenderBackendKind.Vulkan, bool validation = false)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(report);
        var assets = game.Assets ?? throw new InvalidOperationException("The Game has no Asset Service; give it a Content Area to render its World.");
        var backend = TryCreateBackend(kind, validation, report);
        if (backend is null)
        {
            return null;
        }

        GraphicsService? graphics = null;
        SpriteRenderer? sprites = null;
        MeshRenderer? meshes = null;
        GuiRenderer? gui = null;
        try
        {
            var device = DeviceFactory.Create(backend);
            graphics = new GraphicsService(device);
            var format = graphics.BackbufferFormat;
            sprites = new SpriteRenderer(device, EngineShaderModules.Get(EngineShader.Sprite, device), EngineShaderModules.Get(EngineShader.LitSprite, device), format);
            meshes = new MeshRenderer(
                device,
                EngineShaderModules.Get(EngineShader.Pbr, device),
                EngineShaderModules.Get(EngineShader.Shadow, device),
                format,
                graphics.TransientTextures,
                skinnedPbrShader: EngineShaderModules.Get(EngineShader.PbrSkinned, device),
                skinnedShadowShader: EngineShaderModules.Get(EngineShader.ShadowSkinned, device));
            var fonts = new GuiFonts();
            if (fontPath is not null)
            {
                fonts.Add(0, File.ReadAllBytes(fontPath));
            }

            gui = new GuiRenderer(device, EngineShaderModules.Get(EngineShader.Gui, device), format, fonts);

            var time = game.Services.Get<TimeService>();
            var guiService = new GuiService();
            guiService.Attach(game);
            game.Services.Add(graphics);

            var systems = new List<SystemDescriptor>();
            systems.AddRange(TransformSystems.Create());
            systems.AddRange(guiService.Systems());
            systems.AddRange(MeshSystems.Create(meshes, assets, () => time.InterpolationAlpha, graphics));
            systems.AddRange(SpriteSystems.Create(sprites, assets, () => time.InterpolationAlpha, graphics));
            systems.AddRange(GuiSystems.Create(gui, guiService.Themes, assets, graphics, after: [MeshSystems.DrawSystemName, SpriteSystems.DrawSystemName]));
            return new EngineRendering(backend, graphics, guiService, sprites, meshes, gui, systems);
        }
        catch
        {
            gui?.Dispose();
            meshes?.Dispose();
            sprites?.Dispose();
            graphics?.Device.WaitIdle();
            graphics?.Dispose();
            (backend as IDisposable)?.Dispose();
            throw;
        }
    }

    private static IBackend? TryCreateBackend(RenderBackendKind kind, bool validation, Action<string> report)
    {
        var name = kind == RenderBackendKind.D3D12 ? "Direct3D 12" : "Vulkan";
        try
        {
            switch (kind)
            {
                case RenderBackendKind.D3D12:
                    if (!OperatingSystem.IsWindows() || new D3D12AdapterSource().EnumerateAdapters().Count == 0)
                    {
                        report("There is no Direct3D 12 adapter (feature level 11_0) on this machine; the Game runs without drawing.");
                        return null;
                    }

                    return new D3D12Backend(new D3D12BackendOptions { EnableValidation = validation });
                default:
                    if (new VulkanAdapterSource().EnumerateAdapters().Count == 0)
                    {
                        report("There is no Vulkan 1.3 adapter on this machine; the Game runs without drawing.");
                        return null;
                    }

                    return new VulkanBackend(new VulkanBackendOptions { EnableValidation = validation });
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            report($"The {name} Backend could not start; the Game runs without drawing: " + exception.Message);
            return null;
        }
    }

    /// <summary>
    /// Tells the rendering which World the Game runs now: the GUI Service was attached to the World the Game had when the rendering was made, and the dev host swaps in another one when it starts and at every Reload,
    /// so the Service must route input to the new World before the next Frame.
    /// </summary>
    public void UseWorld(World world) => Gui.UseWorld(world);

    /// <summary>Waits for the GPU, then releases the Renderers, the Service and the Backend, in that order.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Graphics.Device.WaitIdle();
        _gui.Dispose();
        _meshes.Dispose();
        _sprites.Dispose();
        Graphics.Dispose();
        (_backend as IDisposable)?.Dispose();
    }
}
