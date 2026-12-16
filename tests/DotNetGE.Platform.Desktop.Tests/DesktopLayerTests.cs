using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using DotNetGE.Bindings.Sdl3;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Platform.Desktop.Tests;

/// <summary>
/// The desktop layer driving a real SDL3 window on SDL's dummy video driver, so no display is needed. Real hardware input cannot be produced here,
/// so input arrives as native events pushed with <c>SDL_PushEvent</c>: they travel the same path from SDL's queue to the Input Batch as a key press does.
/// </summary>
[TestClass]
public sealed unsafe class DesktopLayerTests
{
    private string _storageRoot = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        Sdl3Requirement.Require();
        _storageRoot = Path.Combine(Path.GetTempPath(), "dngeg-desktop-" + Guid.NewGuid().ToString("N"));
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    private DesktopPlatformLayer NewLayer(int width = 640, int height = 480) => new(new DesktopOptions
    {
        Title = "DotNetGE desktop test",
        InitialWidth = width,
        InitialHeight = height,
        VideoDriver = "dummy",
        StorageRoot = _storageRoot,
    });

    private static DesktopPlatformLayer Attach(DesktopPlatformLayer layer, RecordingGame game)
    {
        layer.Attach(game.Game);
        return layer;
    }

    [TestMethod]
    public void The_layer_describes_itself_as_a_desktop_layer_of_this_interface_version()
    {
        using var layer = NewLayer();

        Assert.AreEqual(PlatformInterface.Version, layer.InterfaceVersion);
        Assert.AreEqual(PlatformKind.Desktop, layer.Info.Kind);
        Assert.AreEqual("Desktop", layer.Info.Name);
    }

    [TestMethod]
    public void A_window_opens_and_the_first_Frame_reports_its_Surface_active_with_a_generation()
    {
        using var game = new RecordingGame();
        using var layer = Attach(NewLayer(640, 480), game);

        Assert.IsTrue(layer.Step());

        var frame = game.Frames.Single();
        Assert.AreEqual(LifecycleState.Active, frame.Request.Lifecycle);
        Assert.AreEqual(640, frame.Surface.Width);
        Assert.AreEqual(480, frame.Surface.Height);
        Assert.IsTrue(frame.Surface.DisplayScale > 0f);
        Assert.AreNotEqual(0u, frame.Surface.Generation);
        Assert.IsTrue(layer.Window != null, "a real SDL window exists");
    }

    [TestMethod]
    public void The_dummy_video_driver_has_no_native_window_so_the_Surface_names_none()
    {
        using var game = new RecordingGame();
        using var layer = Attach(NewLayer(), game);

        layer.Step();

        Assert.IsTrue(game.Frames[0].Surface.Window.IsNone, "a window of the dummy driver has no handle a Graphics Backend could present into");
    }

    [TestMethod]
    public void The_Surface_names_the_native_window_a_Graphics_Backend_presents_into_when_the_driver_has_one()
    {
        using var game = new RecordingGame();
        using var layer = Attach(new DesktopPlatformLayer(new DesktopOptions { Title = "DotNetGE desktop test", InitialWidth = 320, InitialHeight = 200, VideoDriver = null, StorageRoot = _storageRoot, Hidden = true }), game);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("SKIPPED: only the Win32 window handle is checked here.");
        }

        layer.Step();

        var window = game.Frames[0].Surface.Window;
        Assert.AreEqual(SurfaceWindowKind.Win32, window.Kind);
        Assert.AreNotEqual((nint)0, window.Handle, "the HWND");
        Assert.AreNotEqual((nint)0, window.Display, "the HINSTANCE the Vulkan surface is created with");
    }

    [TestMethod]
    public void The_Surface_reports_orientation_and_a_physical_density_when_the_display_has_them()
    {
        using var game = new RecordingGame();
        using var layer = Attach(NewLayer(), game);

        layer.Step();

        var surface = game.Frames[0].Surface;
        Assert.IsTrue(Enum.IsDefined(surface.Orientation), "the orientation is one of SDL's");
        Assert.IsTrue(surface.PhysicalDpi >= 0f);
        if (surface.PhysicalDpi > 0f)
        {
            Assert.AreEqual(96f * surface.DisplayScale / SurfaceScaleOfWindow(layer, surface), surface.PhysicalDpi, 0.01f * surface.PhysicalDpi, "no physical-size API exists in SDL3: the density is 96 dpi times the display's content scale");
        }
    }

    private static float SurfaceScaleOfWindow(DesktopPlatformLayer layer, SurfaceDescription surface) =>
        Sdl3.SDL_GetWindowPixelDensity(layer.Window);

    [TestMethod]
    public void Timestamps_are_monotonic_and_start_near_zero()
    {
        using var game = new RecordingGame();
        using var layer = Attach(NewLayer(), game);

        for (var i = 0; i < 5; i++)
        {
            layer.Step();
        }

        var times = game.Frames.Select(f => f.Request.Timestamp).ToArray();
        for (var i = 1; i < times.Length; i++)
        {
            Assert.IsTrue(times[i] >= times[i - 1]);
        }

        Assert.IsTrue(times[0] < TimeSpan.FromSeconds(30));
    }

    [TestMethod]
    public void Resizing_the_window_reaches_the_Game_as_a_new_size_and_a_new_generation()
    {
        using var game = new RecordingGame();
        using var layer = Attach(NewLayer(640, 480), game);
        layer.Step();

        Sdl3.SDL_SetWindowSize(layer.Window, 800, 600);
        Sdl3.SDL_SyncWindow(layer.Window);
        layer.Step();
        layer.Step();

        var first = game.Frames[0].Surface;
        var resized = game.Frames[1].Surface;
        Assert.AreEqual(800, resized.Width);
        Assert.AreEqual(600, resized.Height);
        Assert.AreNotEqual(first.Generation, resized.Generation);
        Assert.AreEqual(resized.Generation, game.Frames[2].Surface.Generation, "the generation holds still while the Surface does");
    }

    [TestMethod]
    public void A_minimised_window_is_a_zero_size_Hidden_Surface_and_Frames_continue()
    {
        using var game = new RecordingGame();
        using var layer = Attach(NewLayer(), game);
        layer.Step();

        PushWindowEvent(layer, SDL_EventType.SDL_EVENT_WINDOW_MINIMIZED);
        Assert.IsTrue(layer.Step());
        Assert.IsTrue(layer.Step());

        var hidden = game.Frames[^1];
        Assert.AreEqual(0, hidden.Surface.Width);
        Assert.AreEqual(0, hidden.Surface.Height);
        Assert.AreEqual(LifecycleState.Hidden, hidden.Request.Lifecycle);
        Assert.AreNotEqual(game.Frames[0].Surface.Generation, hidden.Surface.Generation);

        PushWindowEvent(layer, SDL_EventType.SDL_EVENT_WINDOW_RESTORED);
        layer.Step();

        var restored = game.Frames[^1];
        Assert.AreEqual(640, restored.Surface.Width);
        Assert.AreEqual(LifecycleState.Active, restored.Request.Lifecycle);
        Assert.AreNotEqual(hidden.Surface.Generation, restored.Surface.Generation);
    }

    [TestMethod]
    public void Key_presses_text_pointer_and_wheel_arrive_in_order_in_the_next_Frame()
    {
        using var game = new RecordingGame();
        using var layer = Attach(NewLayer(), game);
        layer.Step();
        var text = (byte*)NativeMemory.AllocZeroed(16);
        try
        {
            "hé"u8.CopyTo(new Span<byte>(text, 16));
            var key = new SDL_Event();
            key.key.type = SDL_EventType.SDL_EVENT_KEY_DOWN;
            key.key.scancode = SDL_Scancode.SDL_SCANCODE_A;
            key.key.key = 0x61;
            key.key.down = 1;
            Push(key);
            var typed = new SDL_Event();
            typed.text.type = SDL_EventType.SDL_EVENT_TEXT_INPUT;
            typed.text.text = text;
            Push(typed);
            var move = new SDL_Event();
            move.motion.type = SDL_EventType.SDL_EVENT_MOUSE_MOTION;
            move.motion.x = 10;
            move.motion.y = 20;
            Push(move);
            var wheel = new SDL_Event();
            wheel.wheel.type = SDL_EventType.SDL_EVENT_MOUSE_WHEEL;
            wheel.wheel.y = 1;
            Push(wheel);

            layer.Step();
        }
        finally
        {
            NativeMemory.Free(text);
        }

        var frame = game.Frames[^1];
        CollectionAssert.AreEqual(
            new[] { InputEventKind.KeyDown, InputEventKind.Text, InputEventKind.PointerMove, InputEventKind.Wheel },
            frame.Events.Select(e => e.Kind).ToArray());
        Assert.AreEqual(4, frame.Events[0].A);
        Assert.AreEqual("hé", frame.Texts[1]);
        Assert.AreEqual(1000, frame.Events[3].B);
        Assert.IsTrue(frame.Events.All(e => e.Timestamp <= frame.Request.Timestamp), "no event is from after its Frame");
        Assert.IsTrue(game.Frames[0].Events.All(e => e.Kind == InputEventKind.FocusGained), "before the pushes the first Frame holds at most the focus the new window got");
    }

    [TestMethod]
    public void An_event_is_delivered_once()
    {
        using var game = new RecordingGame();
        using var layer = Attach(NewLayer(), game);
        var lost = new SDL_Event();
        lost.window.type = SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST;
        Push(lost);

        layer.Step();
        layer.Step();

        Assert.AreEqual(1, game.Frames.Sum(f => f.Of(InputEventKind.FocusLost).Count()));
    }

    [TestMethod]
    public void Closing_the_window_asks_the_Game_to_quit_and_the_Game_decides()
    {
        using var game = new RecordingGame();
        using var layer = Attach(NewLayer(), game);
        layer.Step();
        PushWindowEvent(layer, SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED);

        layer.Step();
        layer.Step();

        Assert.AreEqual(1, game.Frames.Sum(f => f.Of(InputEventKind.QuitRequested).Count()));
        Assert.IsFalse(layer.QuitRequested, "the layer only quits when the Game sends the Quit command");
    }

    [TestMethod]
    public void A_Quit_command_ends_Run()
    {
        using var game = new RecordingGame((platform, frame) =>
        {
            if (frame == 2)
            {
                platform.Quit();
            }
        });
        var layer = NewLayer();

        layer.Run(game.Game);

        Assert.AreEqual(3, game.Frames.Count);
        Assert.IsTrue(layer.QuitRequested);
        layer.Dispose();
    }

    [TestMethod]
    public void A_Storage_write_is_on_disk_when_it_is_acknowledged_and_a_read_returns_it()
    {
        var writeId = 0;
        var readId = 0;
        using var game = new RecordingGame((platform, frame) =>
        {
            if (frame == 0)
            {
                writeId = platform.WriteStorage(StorageArea.UserData, "Slot 1", [1, 2, 3, 4]);
            }

            if (frame == 2)
            {
                readId = platform.ReadStorage(StorageArea.UserData, "Slot 1");
            }
        });
        using var layer = Attach(NewLayer(), game);

        layer.Step();
        layer.Step();
        layer.Step();
        layer.Step();
        layer.Step();

        var completion = game.Frames.SelectMany(f => f.Of(InputEventKind.StorageWriteCompleted)).Single();
        Assert.AreEqual(writeId, completion.A);
        Assert.AreEqual((int)StorageStatus.Ok, completion.B);
        var done = game.Frames.Single(f => f.Of(InputEventKind.StorageReadCompleted).Any());
        var read = done.Of(InputEventKind.StorageReadCompleted).Single();
        Assert.AreEqual(readId, read.A);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, done.Data[Array.IndexOf(done.Events, read)]);
        Assert.AreEqual(1, Directory.GetFiles(Path.Combine(_storageRoot, "user")).Length);
    }

    [TestMethod]
    public void The_two_Storage_Areas_live_in_separate_directories_under_the_storage_root()
    {
        using var game = new RecordingGame((platform, frame) =>
        {
            if (frame == 0)
            {
                platform.WriteStorage(StorageArea.UserData, "a", [1]);
                platform.WriteStorage(StorageArea.Cache, "a", [2]);
            }
        });
        using var layer = Attach(NewLayer(), game);

        layer.Step();

        Assert.AreEqual(1, Directory.GetFiles(Path.Combine(_storageRoot, "user")).Length);
        Assert.AreEqual(1, Directory.GetFiles(Path.Combine(_storageRoot, "cache")).Length);
    }

    [TestMethod]
    public void A_background_notice_gives_one_final_Suspending_Frame_then_withholds_Frames_until_the_foreground_notice()
    {
        using var game = new RecordingGame((platform, frame) =>
        {
            if (frame == 1)
            {
                platform.WriteStorage(StorageArea.UserData, "save", [5]);
            }
        });
        using var layer = Attach(NewLayer(), game);
        layer.Step();
        PushLifecycle(SDL_EventType.SDL_EVENT_WILL_ENTER_BACKGROUND);

        Assert.IsTrue(layer.Step(), "the final Frame");
        var suspending = game.Frames[^1];
        Assert.AreEqual(LifecycleState.Suspending, suspending.Request.Lifecycle);
        Assert.AreEqual(1, File.ReadAllBytes(Directory.GetFiles(Path.Combine(_storageRoot, "user")).Single()).Length, "the write is stored before Step returns");
        Assert.IsTrue(layer.IsSuspended);

        var count = game.Frames.Count;
        Assert.IsFalse(layer.Step());
        Assert.IsFalse(layer.Step());
        Assert.AreEqual(count, game.Frames.Count);

        PushLifecycle(SDL_EventType.SDL_EVENT_DID_ENTER_FOREGROUND);
        Assert.IsTrue(layer.Step());
        var resumed = game.Frames[^1];
        Assert.AreEqual(LifecycleState.Active, resumed.Request.Lifecycle);
        Assert.AreEqual(InputEventKind.Resumed, resumed.Events[0].Kind, "Resumed comes first in the first Frame after the suspension");
        Assert.IsFalse(layer.IsSuspended);
    }

    [TestMethod]
    public void Input_that_arrives_while_suspended_waits_for_the_resumed_Frame()
    {
        using var game = new RecordingGame();
        using var layer = Attach(NewLayer(), game);
        layer.Step();
        PushLifecycle(SDL_EventType.SDL_EVENT_WILL_ENTER_BACKGROUND);
        layer.Step();
        var lost = new SDL_Event();
        lost.window.type = SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST;
        Push(lost);

        layer.Step();
        PushLifecycle(SDL_EventType.SDL_EVENT_DID_ENTER_FOREGROUND);
        layer.Step();

        var resumed = game.Frames[^1];
        CollectionAssert.AreEqual(new[] { InputEventKind.Resumed, InputEventKind.FocusLost }, resumed.Events.Select(e => e.Kind).ToArray());
    }

    [TestMethod]
    public void A_second_layer_can_follow_the_first_in_the_same_process()
    {
        using (var game = new RecordingGame())
        using (var layer = Attach(NewLayer(), game))
        {
            layer.Step();
        }

        using var again = new RecordingGame();
        using var second = Attach(NewLayer(320, 200), again);
        second.Step();

        Assert.AreEqual(320, again.Frames[0].Surface.Width);
    }

    [TestMethod]
    public void Attaching_twice_is_refused()
    {
        using var game = new RecordingGame();
        using var layer = Attach(NewLayer(), game);

        Assert.ThrowsExactly<InvalidOperationException>(() => layer.Attach(game.Game));
    }

    [TestMethod]
    public void Stepping_before_attaching_is_refused()
    {
        using var layer = NewLayer();

        Assert.ThrowsExactly<InvalidOperationException>(() => layer.Step());
    }

    private static void Push(SDL_Event e) => Assert.AreNotEqual((byte)0, Sdl3.SDL_PushEvent(&e), "SDL refused the event");

    private static void PushWindowEvent(DesktopPlatformLayer layer, SDL_EventType type)
    {
        var e = new SDL_Event();
        e.window.type = type;
        e.window.windowID = Sdl3.SDL_GetWindowID(layer.Window);
        Push(e);
    }

    private static void PushLifecycle(SDL_EventType type)
    {
        var e = new SDL_Event();
        e.common.type = (uint)type;
        Push(e);
    }
}
