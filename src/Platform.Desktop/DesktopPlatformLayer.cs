using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using DotNetGE.Bindings.Sdl3;
using DotNetGE.Hosting;

namespace DotNetGE.Platform.Desktop;

/// <summary>
/// The desktop Platform Layer over SDL3 (ADR 0007, ADR 0016, ADR 0033): it opens one window and, every Frame, hands the Game the window's Surface
/// (size in physical pixels, display scale, orientation, physical density) and an Input Batch of what SDL reported since the last Frame. The Game answers with
/// Platform Commands (quit, window title, Storage writes and reads), which the layer carries out after the Frame. Storage is plain files with atomic
/// replace. The operating system's suspension is the one SDL reports as the application going to the background: one final Frame with
/// <see cref="LifecycleState.Suspending"/> (its Storage writes are on disk before it returns), then no Frames until the foreground notice, whose first Frame
/// starts with a <see cref="InputEventKind.Resumed"/> event. Minimising the window is a Surface of zero size and a <see cref="LifecycleState.Hidden"/> Frame.
/// </summary>
/// <remarks>
/// The layer must be driven from the thread that attached it (the operating system ties a window and its events to one thread). <see cref="Run"/> loops
/// on the calling thread until the Game sends the quit command and then disposes the layer; <see cref="Attach"/> and <see cref="Step"/> let a host that owns
/// the loop (an editor, a test) drive it a Frame at a time. A Game that ignores <see cref="InputEventKind.QuitRequested"/> cannot be closed by its window.
/// </remarks>
[UnstableApi]
public sealed unsafe class DesktopPlatformLayer : IPlatformLayer, IStartupPresenter, IAudioSinkProvider, IDisposable
{
    private static readonly object s_sdlGate = new();
    private static int s_sdlUsers;

    private readonly DesktopOptions _options;
    private readonly InputCollector _input = new();
    private readonly List<Completion> _completions = [];
    private readonly List<PlatformCommand> _commands = [];
    private readonly List<InputEvent> _leading = [];
    private readonly List<byte> _data = [];
    private SDL_Window* _window;
    private SdlAudioSink? _audio;
    private bool _holdsAudio;
    private FileStorage? _storage;
    private Game? _game;
    private PlatformService? _platform;
    private ulong _startNanoseconds;
    private TimeSpan _lastNow;
    private int _width;
    private int _height;
    private bool _minimised;
    private bool _backgroundPending;
    private bool _resumeRequested;
    private bool _resumed;
    private bool _suspended;
    private bool _disposed;
    private bool _holdsSdl;
    private uint _generation;
    private (int Width, int Height, float Scale, SurfaceOrientation Orientation, float Dpi) _surfaceKey;

    /// <summary>Creates a layer. Nothing is loaded and no window opens until <see cref="Attach"/> (or <see cref="Run"/>).</summary>
    public DesktopPlatformLayer(DesktopOptions? options = null)
    {
        _options = options ?? new DesktopOptions();
        if (_options.StorageRoot is { } root)
        {
            _storage = new FileStorage(root);
        }
    }

    /// <inheritdoc />
    public int InterfaceVersion => PlatformInterface.Version;

    /// <inheritdoc />
    public PlatformInfo Info { get; } = new("Desktop", PlatformKind.Desktop) { AudioOutput = true };

    /// <summary>Why <see cref="OpenAudioSink"/> returned null (SDL's own words), or null when it has not failed.</summary>
    public string? AudioError { get; private set; }

    /// <summary>True once the Game has issued a <see cref="PlatformCommandKind.Quit"/> command. <see cref="Run"/> then returns.</summary>
    public bool QuitRequested { get; private set; }

    /// <summary>True between the final Suspending Frame and the foreground notice: the layer withholds Frames.</summary>
    public bool IsSuspended => _suspended;

    internal SDL_Window* Window => _window;

    internal FileStorage Storage => _storage ?? throw new InvalidOperationException("The storage root is decided when the layer attaches; call Attach(game) first.");

    internal static StartupFailure LibraryFailure(string tried) =>
        StartupFailure.BootFailed("The SDL3 library the desktop layer needs could not be loaded. " + tried + " Reinstall the application so that the SDL3 native pack sits next to it.");

    /// <summary>
    /// Loads SDL3, opens the window and attaches <paramref name="game"/>, then returns: nothing runs until <see cref="Step"/>. <see cref="Run"/> is this
    /// followed by the loop.
    /// </summary>
    /// <exception cref="InvalidOperationException">A Game is already attached.</exception>
    /// <exception cref="StartupFailedException">SDL3 could not be loaded, started, or opened a window (<see cref="ReasonCode.BootFailed"/>).</exception>
    public void Attach(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_game is not null)
        {
            throw new InvalidOperationException("The desktop layer is already driving a Game.");
        }

        if (!Sdl3Loader.TryLoad(_options.LibraryPath, out var error))
        {
            throw new StartupFailedException(LibraryFailure(error));
        }

        try
        {
            AcquireSdl(_options);
            _holdsSdl = true;
            OpenWindow();
            _storage ??= new FileStorage(DefaultStorageRoot());
            _startNanoseconds = Sdl3.SDL_GetTicksNS();
            _platform = game.Services.Get<PlatformService>();
            _game = game;
        }
        catch
        {
            Release();
            throw;
        }
    }

    /// <summary>Attaches <paramref name="game"/> (see <see cref="Attach"/>) and runs Frames on this thread until the Game sends the quit command, then disposes the layer.</summary>
    /// <exception cref="StartupFailedException">See <see cref="Attach"/>.</exception>
    public void Run(Game game)
    {
        try
        {
            Attach(game);
            var frameNanoseconds = _options.MaxFrameRate > 0 ? 1_000_000_000UL / (ulong)_options.MaxFrameRate : 0UL;
            while (!QuitRequested)
            {
                var started = Sdl3.SDL_GetTicksNS();
                if (!Step())
                {
                    // Suspended: sleep until SDL has something to report (the wait leaves the event in the queue for the next Step).
                    Sdl3.SDL_WaitEventTimeout(null, 100);
                    continue;
                }

                var spent = Sdl3.SDL_GetTicksNS() - started;
                if (frameNanoseconds > spent)
                {
                    Sdl3.SDL_DelayNS(frameNanoseconds - spent);
                }
            }
        }
        finally
        {
            Dispose();
        }
    }

    /// <summary>
    /// Collects what SDL reported since the last call and runs one Frame with it, or none when the layer is suspended (the events then wait for the first
    /// Frame after the foreground notice). A background notice makes this Frame the final one, with <see cref="LifecycleState.Suspending"/>.
    /// </summary>
    /// <returns>True when a Frame ran; false when the layer is suspended.</returns>
    /// <exception cref="InvalidOperationException">No Game is attached.</exception>
    public bool Step()
    {
        var game = _game ?? throw new InvalidOperationException("Call Attach(game) or Run(game) before Step.");
        ObjectDisposedException.ThrowIf(_disposed, this);
        var now = Now();
        PumpEvents(now);
        if (_suspended)
        {
            if (!_resumeRequested)
            {
                return false;
            }

            _suspended = false;
            _resumeRequested = false;
            _resumed = true;
            _audio?.SetInterrupted(false);
        }

        var lifecycle = _backgroundPending ? LifecycleState.Suspending : _minimised ? LifecycleState.Hidden : LifecycleState.Active;
        RunFrame(game, now, lifecycle);
        if (lifecycle == LifecycleState.Suspending)
        {
            _backgroundPending = false;
            _suspended = true;

            // The Frame just run sent the Audio Service's pause-all; the device itself stops being asked for audio until the foreground notice.
            _audio?.SetInterrupted(true);
        }

        return true;
    }

    /// <summary>
    /// Opens the default audio device as the layer's one Audio Sink (ADR 0025): float frames in the mix format, pulled on SDL's audio thread. While the application is
    /// in the background the device is paused and <see cref="IAudioSink.IsOutputDenied"/> is true. Returns null when SDL has no audio device or driver, with the reason in
    /// <see cref="AudioError"/>: a machine without sound plays silently and is never a Start-up Failure.
    /// </summary>
    /// <exception cref="InvalidOperationException">No Game is attached, the layer is disposed, or its Sink is open already.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The channel count or the rate is below one.</exception>
    public IAudioSink? OpenAudioSink(int channelCount, int sampleRate)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_game is null)
        {
            throw new InvalidOperationException("The audio output opens once the layer is attached; call Attach(game) first.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(channelCount, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        if (_audio is not null)
        {
            throw new InvalidOperationException("The layer's audio output is open already.");
        }

        if (!_holdsAudio)
        {
            if (_options.AudioDriver is { } driver)
            {
                fixed (byte* name = "SDL_AUDIO_DRIVER\0"u8)
                fixed (byte* value = Utf8Z(driver))
                {
                    Sdl3.SDL_SetHint(name, value);
                }
            }

            if (Sdl3.SDL_InitSubSystem(Sdl3.SDL_INIT_AUDIO) == 0)
            {
                AudioError = "SDL3 could not start its audio subsystem: " + Sdl3Loader.LastError();
                return null;
            }

            _holdsAudio = true;
        }

        var sink = SdlAudioSink.Open(channelCount, sampleRate, ReleaseAudio, out var error);
        if (sink is null)
        {
            AudioError = "SDL3 could not open an audio device: " + error;
            ReleaseAudio();
            return null;
        }

        AudioError = null;
        _audio = sink;
        if (_suspended)
        {
            sink.SetInterrupted(true);
        }

        return sink;
    }

    private void ReleaseAudio()
    {
        if (_holdsAudio)
        {
            _holdsAudio = false;
            Sdl3.SDL_QuitSubSystem(Sdl3.SDL_INIT_AUDIO);
        }
    }

    /// <summary>
    /// Reports a Start-up Failure (ADR 0022) on standard error and in a native message box (SDL's message box works without a window). It returns; the
    /// Launcher then exits non-zero. When SDL3 itself could not be loaded only standard error is available.
    /// </summary>
    public void Present(StartupFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        var text = failure.Describe();
        Console.Error.WriteLine("DotNetGE could not start: " + text);
        if (!Sdl3Loader.TryLoad(_options.LibraryPath, out _))
        {
            return;
        }

        fixed (byte* title = Utf8Z("DotNetGE could not start"))
        fixed (byte* message = Utf8Z(text))
        {
            Sdl3.SDL_ShowSimpleMessageBox(Sdl3.SDL_MESSAGEBOX_ERROR, title, message, null);
        }
    }

    /// <summary>Closes the window and releases SDL3 when this was the last layer using it. Safe to call twice.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Release();
    }

    private static void AcquireSdl(DesktopOptions options)
    {
        lock (s_sdlGate)
        {
            if (s_sdlUsers == 0)
            {
                if (options.VideoDriver is { } driver)
                {
                    fixed (byte* name = "SDL_VIDEO_DRIVER\0"u8)
                    fixed (byte* value = Utf8Z(driver))
                    {
                        Sdl3.SDL_SetHint(name, value);
                    }
                }

                if (Sdl3.SDL_Init(Sdl3.SDL_INIT_VIDEO) == 0)
                {
                    throw new StartupFailedException(StartupFailure.BootFailed("SDL3 could not start its video subsystem: " + Sdl3Loader.LastError()));
                }

                fixed (byte* name = Utf8Z(options.Title))
                {
                    Sdl3.SDL_SetAppMetadata(name, null, null);
                }
            }

            s_sdlUsers++;
        }
    }

    private static void ReleaseSdl()
    {
        lock (s_sdlGate)
        {
            if (--s_sdlUsers == 0)
            {
                Sdl3.SDL_Quit();
            }
        }
    }

    private void OpenWindow()
    {
        var flags = Sdl3.SDL_WINDOW_HIGH_PIXEL_DENSITY | (_options.Resizable ? Sdl3.SDL_WINDOW_RESIZABLE : 0UL) | (_options.Hidden ? Sdl3.SDL_WINDOW_HIDDEN : 0UL);
        fixed (byte* title = Utf8Z(_options.Title))
        {
            _window = Sdl3.SDL_CreateWindow(title, _options.InitialWidth, _options.InitialHeight, flags);
        }

        if (_window == null)
        {
            throw new StartupFailedException(StartupFailure.BootFailed("SDL3 could not open the window: " + Sdl3Loader.LastError()));
        }

        Sdl3.SDL_StartTextInput(_window);
    }

    private string DefaultStorageRoot()
    {
        fixed (byte* organization = Utf8Z(_options.Organization))
        fixed (byte* application = Utf8Z(_options.Application))
        {
            var path = Sdl3.SDL_GetPrefPath(organization, application);
            if (path != null)
            {
                var text = Sdl3Loader.Utf8(path);
                Sdl3.SDL_free(path);
                if (!string.IsNullOrEmpty(text))
                {
                    return text;
                }
            }
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), _options.Organization, _options.Application);
    }

    private void Release()
    {
        // The device closes before the subsystem it runs on and before SDL itself shuts down.
        if (_audio is { } audio)
        {
            _audio = null;
            audio.Dispose();
        }

        ReleaseAudio();
        if (_window != null)
        {
            Sdl3.SDL_DestroyWindow(_window);
            _window = null;
        }

        if (_holdsSdl)
        {
            _holdsSdl = false;
            ReleaseSdl();
        }
    }

    // Every event of a Frame carries the time the layer observed it (the start of the Step), so none is ever later than its Frame.
    private TimeSpan Now()
    {
        var elapsed = TimeSpan.FromTicks((long)((Sdl3.SDL_GetTicksNS() - _startNanoseconds) / 100UL));
        if (elapsed < _lastNow)
        {
            elapsed = _lastNow;
        }

        _lastNow = elapsed;
        return elapsed;
    }

    private void PumpEvents(TimeSpan now)
    {
        var density = Sdl3.SDL_GetWindowPixelDensity(_window);
        if (!(density > 0f))
        {
            density = 1f;
        }

        SDL_Event e = default;
        while (Sdl3.SDL_PollEvent(&e) != 0)
        {
            switch ((SDL_EventType)e.type)
            {
                case SDL_EventType.SDL_EVENT_WILL_ENTER_BACKGROUND:
                    if (_suspended)
                    {
                        // Backgrounded again before the foreground notice was acted on: it stays suspended.
                        _resumeRequested = false;
                    }
                    else
                    {
                        _backgroundPending = true;
                    }

                    continue;
                case SDL_EventType.SDL_EVENT_DID_ENTER_FOREGROUND:
                    if (_suspended)
                    {
                        _resumeRequested = true;
                    }
                    else
                    {
                        // Foregrounded before the final Frame ran: the application never left.
                        _backgroundPending = false;
                    }

                    continue;
                case SDL_EventType.SDL_EVENT_WINDOW_MINIMIZED:
                    _minimised = true;
                    break;
                case SDL_EventType.SDL_EVENT_WINDOW_RESTORED:
                    _minimised = false;
                    break;
            }

            SdlEventTranslator.Translate(in e, now, density, _input);
        }
    }

    private SurfaceDescription ReadSurface()
    {
        if (!_minimised)
        {
            int width;
            int height;
            if (Sdl3.SDL_GetWindowSizeInPixels(_window, &width, &height) != 0)
            {
                _width = width;
                _height = height;
            }
        }

        var scale = Sdl3.SDL_GetWindowDisplayScale(_window);
        if (!(scale > 0f))
        {
            scale = 1f;
        }

        // SDL3 has no physical-size API, so the density is the 96 dpi baseline times the display's content scale (the window's display scale without its pixel density).
        var density = Sdl3.SDL_GetWindowPixelDensity(_window);
        var dpi = density > 0f ? 96f * scale / density : 0f;
        var display = Sdl3.SDL_GetDisplayForWindow(_window);
        var orientation = display != 0 ? ToOrientation(Sdl3.SDL_GetCurrentDisplayOrientation(display)) : SurfaceOrientation.Unknown;

        var key = (Width: _minimised ? 0 : _width, Height: _minimised ? 0 : _height, Scale: scale, Orientation: orientation, Dpi: dpi);
        if (_generation == 0 || key != _surfaceKey)
        {
            _generation++;
            _surfaceKey = key;
        }

        return new SurfaceDescription(key.Width, key.Height, scale, _generation, orientation, dpi).WithWindow(ReadNativeWindow());
    }

    /// <summary>The operating system's window under the SDL window, which a Graphics Backend presents into. The dummy driver and any driver without a native handle give none.</summary>
    private SurfaceWindow ReadNativeWindow()
    {
        var properties = Sdl3.SDL_GetWindowProperties(_window);
        if (properties == 0)
        {
            return default;
        }

        var hwnd = (nint)Pointer(properties, Sdl3.SDL_PROP_WINDOW_WIN32_HWND_POINTER);
        if (hwnd != 0)
        {
            return new SurfaceWindow(SurfaceWindowKind.Win32, (nint)Pointer(properties, Sdl3.SDL_PROP_WINDOW_WIN32_INSTANCE_POINTER), hwnd);
        }

        var xWindow = Number(properties, Sdl3.SDL_PROP_WINDOW_X11_WINDOW_NUMBER);
        if (xWindow != 0)
        {
            return new SurfaceWindow(SurfaceWindowKind.Xlib, (nint)Pointer(properties, Sdl3.SDL_PROP_WINDOW_X11_DISPLAY_POINTER), (nint)xWindow);
        }

        var surface = (nint)Pointer(properties, "SDL.window.wayland.surface"u8);
        if (surface != 0)
        {
            return new SurfaceWindow(SurfaceWindowKind.Wayland, (nint)Pointer(properties, "SDL.window.wayland.display"u8), surface);
        }

        return default;
    }

    // SDL's property names are NUL-terminated C strings; the generated constants are UTF-8 literals, and a UTF-8 literal in .NET is NUL-terminated in memory.
    private static void* Pointer(uint properties, ReadOnlySpan<byte> name)
    {
        fixed (byte* key = name)
        {
            return Sdl3.SDL_GetPointerProperty(properties, key, null);
        }
    }

    private static long Number(uint properties, ReadOnlySpan<byte> name)
    {
        fixed (byte* key = name)
        {
            return Sdl3.SDL_GetNumberProperty(properties, key, 0);
        }
    }

    private static SurfaceOrientation ToOrientation(SDL_DisplayOrientation orientation) => orientation switch
    {
        SDL_DisplayOrientation.SDL_ORIENTATION_LANDSCAPE => SurfaceOrientation.Landscape,
        SDL_DisplayOrientation.SDL_ORIENTATION_LANDSCAPE_FLIPPED => SurfaceOrientation.LandscapeFlipped,
        SDL_DisplayOrientation.SDL_ORIENTATION_PORTRAIT => SurfaceOrientation.Portrait,
        SDL_DisplayOrientation.SDL_ORIENTATION_PORTRAIT_FLIPPED => SurfaceOrientation.PortraitFlipped,
        _ => SurfaceOrientation.Unknown,
    };

    private void RunFrame(Game game, TimeSpan now, LifecycleState lifecycle)
    {
        _leading.Clear();
        _data.Clear();
        if (_resumed)
        {
            _leading.Add(new InputEvent(InputEventKind.Resumed, now));
        }

        var completed = _completions.Count;
        for (var i = 0; i < completed; i++)
        {
            var completion = _completions[i];
            if (completion.IsRead)
            {
                _leading.Add(new InputEvent(InputEventKind.StorageReadCompleted, now, completion.Id, (int)completion.Status, _data.Count, completion.Bytes.Length));
                _data.AddRange(completion.Bytes);
            }
            else
            {
                _leading.Add(new InputEvent(InputEventKind.StorageWriteCompleted, now, completion.Id, (int)completion.Status));
            }
        }

        var batch = _input.ToBatch(CollectionsMarshal.AsSpan(_leading), CollectionsMarshal.AsSpan(_data));
        try
        {
            game.Frame(new FrameRequest(now, ReadSurface(), lifecycle), batch);
        }
        finally
        {
            Collect();
        }

        // A refused Frame (a re-entrant one, say) leaves the undelivered events and completions where they were.
        _input.Clear();
        _completions.RemoveRange(0, completed);
        _resumed = false;
    }

    private void Collect()
    {
        _commands.Clear();
        _platform!.DrainCommands(_commands);
        foreach (var command in _commands)
        {
            switch (command.Kind)
            {
                case PlatformCommandKind.Quit:
                    QuitRequested = true;
                    break;
                case PlatformCommandKind.SetWindowTitle:
                    fixed (byte* title = Utf8Z(command.Text ?? string.Empty))
                    {
                        Sdl3.SDL_SetWindowTitle(_window, title);
                    }

                    break;
                case PlatformCommandKind.StorageWrite:
                    _completions.Add(new Completion(false, command.Id, Storage.Write(command.Area, command.Text!, command.Data.Span), []));
                    break;
                case PlatformCommandKind.StorageRead:
                    var status = Storage.Read(command.Area, command.Text!, out var bytes);
                    _completions.Add(new Completion(true, command.Id, status, bytes));
                    break;
            }
        }
    }

    private static byte[] Utf8Z(string text)
    {
        var bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }

    private readonly record struct Completion(bool IsRead, int Id, StorageStatus Status, byte[] Bytes);
}
