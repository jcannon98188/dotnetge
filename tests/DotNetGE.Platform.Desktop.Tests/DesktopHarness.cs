using System;
using System.IO;
using DotNetGE.Bindings.Sdl3;
using DotNetGE.Conformance.Platform;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;

namespace DotNetGE.Platform.Desktop.Tests;

/// <summary>
/// Wires the desktop layer to the Platform Layer Conformance Suite on SDL's dummy video driver. The suite plays the operating system, so the
/// harness does too: it sends the layer the notices a desktop session would (the background and foreground notices of a suspension, a minimised or
/// resized window) as native events, and the layer is stepped by the pump.
/// </summary>
internal sealed unsafe class DesktopHarness : IPlatformLayerHarness
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "dngeg-conformance-" + Guid.NewGuid().ToString("N"));
    private readonly DesktopPlatformLayer _layer;
    private readonly AttachingLayer _entry;
    private bool _minimised;

    public DesktopHarness()
    {
        _layer = new DesktopPlatformLayer(new DesktopOptions
        {
            Title = "DotNetGE conformance",
            InitialWidth = 1280,
            InitialHeight = 720,
            VideoDriver = "dummy",
            StorageRoot = _storageRoot,
        });
        _entry = new AttachingLayer(_layer);
    }

    public IPlatformLayer Layer => _entry;

    public bool CanFailStorageWrites => true;

    public int Pump(int frames)
    {
        var delivered = 0;
        for (var i = 0; i < frames && _layer.Step(); i++)
        {
            delivered++;
        }

        return delivered;
    }

    public void Suspend()
    {
        PushLifecycle(SDL_EventType.SDL_EVENT_WILL_ENTER_BACKGROUND);
        _layer.Step();
    }

    public void Resume() => PushLifecycle(SDL_EventType.SDL_EVENT_DID_ENTER_FOREGROUND);

    public void SetSurface(int width, int height)
    {
        var window = _layer.Window;
        if (width == 0 && height == 0)
        {
            // A real window manager minimises through SDL_MinimizeWindow; SDL's dummy driver cannot, so the harness delivers the notice it would send.
            if (Sdl3.SDL_MinimizeWindow(window) == 0)
            {
                PushWindowEvent(SDL_EventType.SDL_EVENT_WINDOW_MINIMIZED);
            }

            _minimised = true;
            return;
        }

        if (_minimised)
        {
            if (Sdl3.SDL_RestoreWindow(window) == 0)
            {
                PushWindowEvent(SDL_EventType.SDL_EVENT_WINDOW_RESTORED);
            }

            _minimised = false;
        }

        Sdl3.SDL_SetWindowSize(window, width, height);
        Sdl3.SDL_SyncWindow(window);
    }

    public byte[]? ReadStored(StorageArea area, string name) =>
        _layer.Storage.Read(area, name, out var bytes) == StorageStatus.Ok ? bytes : null;

    public void FailNextStorageWrite() => _layer.Storage.FailNextWrite = true;

    public void Dispose()
    {
        _layer.Dispose();
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    private static void PushLifecycle(SDL_EventType type)
    {
        var e = new SDL_Event();
        e.common.type = (uint)type;
        Sdl3.SDL_PushEvent(&e);
    }

    private void PushWindowEvent(SDL_EventType type)
    {
        var e = new SDL_Event();
        e.window.type = type;
        e.window.windowID = Sdl3.SDL_GetWindowID(_layer.Window);
        Sdl3.SDL_PushEvent(&e);
    }

    /// <summary>The suite hands the layer a Game with Run and expects it back at once; the desktop layer would loop there, so the suite gets the attaching entry point.</summary>
    private sealed class AttachingLayer(DesktopPlatformLayer inner) : IPlatformLayer
    {
        public int InterfaceVersion => inner.InterfaceVersion;

        public PlatformInfo Info => inner.Info;

        public void Run(Game game) => inner.Attach(game);
    }
}
