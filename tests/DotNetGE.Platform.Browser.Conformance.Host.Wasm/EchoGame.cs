using System;
using System.Runtime.Versioning;
using System.Text;
using DotNetGE.Hosting;
using DotNetGE.Platform.Browser;
using DotNetGE.Systems;

namespace DotNetGE.Platform.Browser.Conformance.Host;

/// <summary>
/// A tiny Game for the Shim's own Cases: it reports what the platform handed it by setting the window title (which the Shim applies to the page), so a
/// Case can dispatch DOM events and read <c>document.title</c> back. It writes a blob on its first Frame and reads it back when the write completes, and writes
/// a second blob in the final Suspending Frame.
/// </summary>
[SupportedOSPlatform("browser")]
internal static class EchoGame
{
    public static void Start()
    {
        PlatformService? platform = null;
        var frame = 0;
        var helloId = -1;
        var game = new Game(
        [
            new SystemDescriptor("Echo", Phase.Input, (_, _) =>
            {
                var batch = platform!.Input;
                var request = platform.Request;
                foreach (var e in batch.Events.Span)
                {
                    switch (e.Kind)
                    {
                        case InputEventKind.KeyDown:
                            platform.SetWindowTitle($"key-down:{e.A}:{e.B}");
                            break;
                        case InputEventKind.KeyUp:
                            platform.SetWindowTitle($"key-up:{e.A}:{e.B}");
                            break;
                        case InputEventKind.Text:
                            platform.SetWindowTitle("text:" + new string(batch.TextOf(e)));
                            break;
                        case InputEventKind.PointerMove:
                            platform.SetWindowTitle($"pointer-move:{e.A}:{e.B}");
                            break;
                        case InputEventKind.PointerDown:
                            platform.SetWindowTitle($"pointer-down:{e.A}:{e.B}:{e.C}");
                            break;
                        case InputEventKind.PointerUp:
                            platform.SetWindowTitle($"pointer-up:{e.A}:{e.B}:{e.C}");
                            break;
                        case InputEventKind.Resumed:
                            platform.SetWindowTitle("resumed");
                            break;
                        case InputEventKind.StorageWriteCompleted when e.A == helloId:
                            platform.ReadStorage(StorageArea.UserData, "hello");
                            break;
                        case InputEventKind.StorageReadCompleted:
                            platform.SetWindowTitle($"stored:{e.B}:{Encoding.UTF8.GetString(batch.DataOf(e))}");
                            break;
                    }
                }

                if (frame++ == 0)
                {
                    helloId = platform.WriteStorage(StorageArea.UserData, "hello", "world"u8);
                    platform.SetWindowTitle($"surface:{request.Surface.Width}x{request.Surface.Height}@{request.Surface.DisplayScale}");
                }

                if (request.Lifecycle == LifecycleState.Suspending)
                {
                    platform.WriteStorage(StorageArea.UserData, "suspended", "bye"u8);
                }
            }),
        ]);
        platform = game.Services.Get<PlatformService>();
        BrowserHost.Start(game);
    }
}
