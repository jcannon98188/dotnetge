using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using DotNetGE.Rhi;

namespace DotNetGE.Rhi.D3D12.Tests;

/// <summary>A small window that is never shown, to give the swapchain tests a real Win32 window. The tests are inconclusive elsewhere.</summary>
[SuppressMessage("Interoperability", "SYSLIB1054:Use LibraryImportAttribute", Justification = "A test helper that calls a few Win32 functions once.")]
[SuppressMessage("Globalization", "CA2101:Specify marshaling for P/Invoke string arguments", Justification = "Wide strings.")]
internal sealed class HiddenWindow : IDisposable
{
    private const uint WsPopup = 0x80000000;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private nint _handle;

    public HiddenWindow()
    {
        // The predefined STATIC class needs no window procedure; a popup without WS_VISIBLE is never shown.
        Instance = GetModuleHandleW(0);
        _handle = CreateWindowExW(0, "STATIC", "DotNetGE D3D12 test", WsPopup, 0, 0, 64, 64, 0, 0, Instance, 0);
        if (_handle == 0)
        {
            throw new InvalidOperationException($"CreateWindowEx failed: {Marshal.GetLastWin32Error()}.");
        }
    }

    public nint Instance { get; }

    public nint Handle => _handle;

    public NativeWindow Native => new(NativeWindowKind.Win32, Instance, _handle);

    /// <summary>Resizes the window as the user would.</summary>
    public void Resize(int width, int height)
    {
        if (!SetWindowPos(_handle, 0, 0, 0, width, height, SwpNoMove | SwpNoZOrder | SwpNoActivate))
        {
            throw new InvalidOperationException($"SetWindowPos failed: {Marshal.GetLastWin32Error()}.");
        }
    }

    public SurfaceTarget Target(uint generation, uint width = 64, uint height = 64) => new(Native, width, height, generation);

    /// <summary>Destroys the window while the Backend still presents to it: the OS surface is gone.</summary>
    public void Destroy()
    {
        if (_handle != 0)
        {
            DestroyWindow(_handle);
            _handle = 0;
        }
    }

    public void Dispose() => Destroy();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint window);

    [DllImport("kernel32.dll")]
    private static extern nint GetModuleHandleW(nint name);
}
