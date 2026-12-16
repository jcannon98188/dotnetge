using System;
using DotNetGE.Bindings.D3D12;
using Dev = DotNetGE.Bindings.D3D12.Device;

namespace DotNetGE.Rhi.D3D12;

// Presentation (ADR 0033): a flip-model swapchain on the desktop window's HWND. The shape follows the Vulkan Backend: surface loss is recoverable (a lost or zero-size Surface drops the
// swapchain, a Surface with a new generation makes a new one), a resize of the same generation remakes only the buffers, and device loss is fatal and surfaces through the result checks.
public sealed unsafe partial class D3D12Backend : IPresentingBackend
{
    /// <summary>Three buffers: a Frame can be rendering while another is queued for presentation and a third is on screen.</summary>
    private const uint SwapchainBufferCount = 3;

    private const Format SwapchainFormat = Format.B8G8R8A8Unorm;

    /// <summary><c>HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE)</c>: the window no longer exists.</summary>
    private const int InvalidWindowHandle = unchecked((int)0x80070578);

    /// <summary><c>E_HANDLE</c>.</summary>
    private const int InvalidHandle = unchecked((int)0x80070006);

    private void* _factory;
    private void* _swapchain;
    private readonly void*[] _swapchainBuffers = new void*[SwapchainBufferCount];
    private readonly DescriptorBlock[] _swapchainViews = new DescriptorBlock[SwapchainBufferCount];
    private uint _swapchainWidth;
    private uint _swapchainHeight;
    private SurfaceTarget? _target;
    private TextureEntry? _backbuffer;
    private int _acquiredIndex = -1;
    private bool _needsRecreate;
    private bool _surfaceLost;

    /// <inheritdoc />
    public TextureFormat SurfaceFormat => TextureFormat.Bgra8Unorm;

    /// <inheritdoc />
    public SurfaceStatus ConfigureSurface(SurfaceTarget? target)
    {
        _cx.ThrowIfLost();
        if (target is not { Width: > 0, Height: > 0 } t)
        {
            DropSurface();
            return SurfaceStatus.Unavailable;
        }

        if (t.Window.Kind != NativeWindowKind.Win32)
        {
            throw new InvalidOperationException($"The D3D12 Backend presents to Win32 windows: a {t.Window.Kind} window is not one.");
        }

        if (_target is { } current && current.Window == t.Window && current.Generation == t.Generation)
        {
            if (current.Width == t.Width && current.Height == t.Height && _swapchain is not null && !_needsRecreate && !_surfaceLost)
            {
                return SurfaceStatus.Ready;
            }

            // The same Surface at a new size (or a swapchain that went out of date): only the buffers are remade.
            Drain();
            _target = t;
            return RebuildSwapchain() ? SurfaceStatus.Ready : SurfaceStatus.Unavailable;
        }

        DropSurface();
        _target = t;
        return RebuildSwapchain() ? SurfaceStatus.Ready : SurfaceStatus.Unavailable;
    }

    /// <inheritdoc />
    public bool TryAcquireBackbuffer(out uint width, out uint height)
    {
        width = 0;
        height = 0;
        _cx.ThrowIfLost();
        if (_surfaceLost)
        {
            DropSurface();
        }

        if (_target is null)
        {
            return false;
        }

        if (_swapchain is null || _needsRecreate)
        {
            Drain();
            if (!RebuildSwapchain())
            {
                return false;
            }
        }

        // Without a vsync-paced acquire call, the swapchain itself names the buffer this Frame renders to.
        _acquiredIndex = (int)DxgiSwapChain.GetCurrentBackBufferIndex(_swapchain);
        width = _swapchainWidth;
        height = _swapchainHeight;
        return true;
    }

    /// <inheritdoc />
    public void BindBackbuffer(TextureHandle backbuffer)
    {
        if (_acquiredIndex < 0)
        {
            throw new InvalidOperationException("BindBackbuffer was called without an acquired swapchain buffer.");
        }

        var resource = _swapchainBuffers[_acquiredIndex];
        ResourceDesc desc;
        Resource.GetDesc(resource, &desc);
        _backbuffer = new TextureEntry
        {
            Resource = resource,
            RhiFormat = TextureFormat.Bgra8Unorm,
            Desc = desc,
            ViewFormat = SwapchainFormat,
            CopyFormat = SwapchainFormat,
            Width = _swapchainWidth,
            Height = _swapchainHeight,
            Layers = 1,
            Mips = 1,
            BytesPerTexel = 4,
            HasAttachmentView = true,
            AttachmentBlock = _swapchainViews[_acquiredIndex],
            Owned = false,
            State = ResourceStates.Common,
        };
        _textures[backbuffer.Value] = _backbuffer;
    }

    /// <summary>The backbuffer this Frame renders to, if there is one; the Frame being submitted takes it, so the next Frame acquires its own.</summary>
    private TextureEntry? TakeBackbuffer()
    {
        var backbuffer = _backbuffer;
        _backbuffer = null;
        _acquiredIndex = -1;
        return backbuffer;
    }

    /// <summary>Queues the presentation of the Frame's backbuffer. Returns the HRESULT; the caller decides what it means once the Frame is tracked.</summary>
    private int Present() => _cx.Faults.TakePresent() ?? DxgiSwapChain.Present(_swapchain, 1, 0);

    private void HandlePresentResult(int hr)
    {
        if (hr >= 0)
        {
            // Success, including DXGI_STATUS_OCCLUDED: a minimised window is not an error.
            return;
        }

        if (IsSurfaceLoss(hr))
        {
            // The OS surface is gone. Nothing can be done until the Platform Layer reports a new Surface generation; the next acquire drops what is left.
            _surfaceLost = true;
            return;
        }

        _cx.Check(hr, "presenting a swapchain buffer");
    }

    private static bool IsSurfaceLoss(int hr) => hr is DxgiError.InvalidCall or InvalidWindowHandle or InvalidHandle;

    /// <summary>Waits until the GPU is done with everything (a Frame's fence is signalled after its present, so that includes presentation): the swapchain can then be remade or released safely.</summary>
    private void Drain()
    {
        if (_cx.IsLost)
        {
            return;
        }

        PollFrames(wait: true);
    }

    /// <summary>Makes the swapchain for the current target, or resizes the one there is. False when the target cannot hold one right now (a lost window).</summary>
    private bool RebuildSwapchain()
    {
        _needsRecreate = false;
        _surfaceLost = false;
        _backbuffer = null;
        _acquiredIndex = -1;
        if (_target is not { } target)
        {
            return false;
        }

        ReleaseSwapchainBuffers();
        if (_swapchain is null)
        {
            if (!CreateSwapchain(target))
            {
                return false;
            }
        }
        else
        {
            var hr = DxgiSwapChain.ResizeBuffers(_swapchain, SwapchainBufferCount, target.Width, target.Height, Format.Unknown, 0);
            if (IsSurfaceLoss(hr))
            {
                DropSurface();
                return false;
            }

            _cx.Check(hr, "resizing the swapchain");
        }

        _swapchainWidth = target.Width;
        _swapchainHeight = target.Height;
        CollectSwapchainBuffers();
        return true;
    }

    private bool CreateSwapchain(SurfaceTarget target)
    {
        if (_factory is null)
        {
            _factory = _cx.Library.NewFactory();
        }

        var window = target.Window.Window;
        var desc = new SwapChainDesc1
        {
            Width = target.Width,
            Height = target.Height,
            Format = SwapchainFormat,
            SampleDesc = new SampleDesc { Count = 1 },
            BufferUsage = DxgiUsage.RenderTargetOutput,
            BufferCount = SwapchainBufferCount,
            Scaling = SwapChainScaling.Stretch,
            SwapEffect = SwapEffect.FlipDiscard,
        };
        void* created = null;
        var hr = DxgiFactory.CreateSwapChainForHwnd(_factory, _cx.Queue, window, &desc, null, null, &created);
        if (IsSurfaceLoss(hr))
        {
            DropSurface();
            return false;
        }

        _cx.Check(hr, "creating the swapchain");
        var iid = Iid.DxgiSwapChain3;
        void* swapchain = null;
        var query = Com.QueryInterface(created, &iid, &swapchain);
        Com.Release(created);
        _cx.Check(query, "asking the swapchain for IDXGISwapChain3");
        _swapchain = swapchain;

        // The window is the Platform Layer's: DXGI must not swallow Alt+Enter and switch it to fullscreen behind the layer's back.
        DxgiFactory.MakeWindowAssociation(_factory, window, WindowAssociation.NoAltEnter);
        return true;
    }

    /// <summary>Takes the swapchain's buffers and gives each a render target view that lives as long as the buffer.</summary>
    private void CollectSwapchainBuffers()
    {
        for (uint i = 0; i < SwapchainBufferCount; i++)
        {
            var iid = Iid.Resource;
            void* buffer = null;
            _cx.Check(DxgiSwapChain.GetBuffer(_swapchain, i, &iid, &buffer), "getting a swapchain buffer");
            _swapchainBuffers[i] = buffer;
            _swapchainViews[i] = _rtv.Allocate(1);
            var view = new RenderTargetViewDesc { Format = SwapchainFormat, ViewDimension = RtvDimension.Texture2D, MipSlice = 0 };
            Dev.CreateRenderTargetView(_cx.Device, buffer, &view, _rtv.Handle(_swapchainViews[i]));
        }
    }

    /// <summary>Releases every reference to the swapchain's buffers (a resize needs that). The GPU must be idle.</summary>
    private void ReleaseSwapchainBuffers()
    {
        for (var i = 0; i < _swapchainBuffers.Length; i++)
        {
            if (_swapchainBuffers[i] is null)
            {
                continue;
            }

            _rtv.Free(_swapchainViews[i]);
            Com.Release(_swapchainBuffers[i]);
            _swapchainBuffers[i] = null;
        }
    }

    /// <summary>Drops the swapchain, so the OS can free the window's native resources. The Surface can be configured again afterwards.</summary>
    private void DropSurface()
    {
        Drain();
        DestroySwapchain();
        _target = null;
        _needsRecreate = false;
        _surfaceLost = false;
    }

    private void DestroySwapchain()
    {
        _backbuffer = null;
        _acquiredIndex = -1;
        ReleaseSwapchainBuffers();
        Com.Release(_swapchain);
        _swapchain = null;
    }

    private void TearDownPresentation()
    {
        DestroySwapchain();
        Com.Release(_factory);
        _factory = null;
    }
}
