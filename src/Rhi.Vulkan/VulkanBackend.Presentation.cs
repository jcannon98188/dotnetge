using System;
using DotNetGE.Bindings.Vulkan;

namespace DotNetGE.Rhi.Vulkan;

// Presentation (ADR 0033): the surface and swapchain on the desktop window. Surface loss is recoverable: a lost or zero-size Surface drops the swapchain and the
// surface, and a Surface with a new generation makes both again. Device loss is not handled here: it is fatal and surfaces through the result checks.
public sealed unsafe partial class VulkanBackend
{
    private readonly record struct Acquired(uint Index, VkSemaphore AcquireSemaphore);

    private VkSurfaceKHR _surface;
    private VkSwapchainKHR _swapchain;
    private VkImage[] _swapchainImages = [];
    private VkImageView[] _swapchainViews = [];
    private VkSemaphore[] _renderFinished = [];
    private VkSemaphore[] _acquireSemaphores = [];
    private int _acquireCursor;
    private VkExtent2D _extent;
    private TextureFormat _surfaceFormat = TextureFormat.Bgra8Unorm;
    private SurfaceTarget? _target;
    private Acquired? _acquired;
    private bool _needsRecreate;
    private bool _surfaceLost;

    private void InitializePresentation()
    {
    }

    /// <inheritdoc />
    public TextureFormat SurfaceFormat => _surfaceFormat;

    /// <inheritdoc />
    public SurfaceStatus ConfigureSurface(SurfaceTarget? target)
    {
        _cx.ThrowIfLost();
        if (target is not { Width: > 0, Height: > 0 } t)
        {
            DropSurface();
            return SurfaceStatus.Unavailable;
        }

        if (!_cx.HasSwapchain)
        {
            throw new InvalidOperationException($"The Vulkan adapter '{_cx.Adapter.Name}' cannot present: it needs VK_KHR_swapchain and a surface extension for this platform.");
        }

        if (_target is { } current && current.Window == t.Window && current.Generation == t.Generation && _surface.Handle != 0)
        {
            if (current.Width == t.Width && current.Height == t.Height && _swapchain.Handle != 0 && !_needsRecreate && !_surfaceLost)
            {
                return SurfaceStatus.Ready;
            }

            // The same Surface at a new size (or an out-of-date swapchain): only the swapchain is remade.
            Drain();
            _target = t;
            return RebuildSwapchain() ? SurfaceStatus.Ready : SurfaceStatus.Unavailable;
        }

        DropSurface();
        if (!CreateSurface(t.Window))
        {
            return SurfaceStatus.Unavailable;
        }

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

        if (_surface.Handle == 0)
        {
            return false;
        }

        if (_acquired is not null)
        {
            width = _extent.width;
            height = _extent.height;
            return true;
        }

        if (_swapchain.Handle == 0 || _needsRecreate)
        {
            Drain();
            if (!RebuildSwapchain())
            {
                return false;
            }
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var semaphore = _acquireSemaphores[_acquireCursor++ % _acquireSemaphores.Length];
            uint index = 0;
            var result = _cx.Faults.TakeAcquire() ?? Vk.vkAcquireNextImageKHR(_cx.Device, _swapchain, 1_000_000_000, semaphore, default, &index);
            switch (result)
            {
                case VkResult.VK_SUCCESS:
                    break;
                case VkResult.VK_SUBOPTIMAL_KHR:
                    NoteSuboptimal();
                    break;
                case VkResult.VK_ERROR_OUT_OF_DATE_KHR:
                    Drain();
                    if (!RebuildSwapchain())
                    {
                        return false;
                    }

                    continue;
                case VkResult.VK_ERROR_SURFACE_LOST_KHR:
                    DropSurface();
                    return false;
                case VkResult.VK_TIMEOUT or VkResult.VK_NOT_READY:
                    return false;
                default:
                    _cx.Check(result, "acquiring a swapchain image");
                    return false;
            }

            _acquired = new Acquired(index, semaphore);
            width = _extent.width;
            height = _extent.height;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public void BindBackbuffer(TextureHandle backbuffer)
    {
        var image = _acquired ?? throw new InvalidOperationException("BindBackbuffer was called without an acquired swapchain image.");
        _textures[backbuffer.Value] = new TextureEntry
        {
            Image = _swapchainImages[image.Index],
            AttachView = _swapchainViews[image.Index],
            Format = _surfaceFormat,
            Width = _extent.width,
            Height = _extent.height,
            Layers = 1,
            Mips = 1,
            Owned = false,
        };
    }

    /// <summary>Presents the image acquired for this Frame. Called right after the Frame's submit, which signals the semaphore presentation waits on.</summary>
    private void Present()
    {
        var image = _acquired!.Value;
        _acquired = null;
        var wait = _renderFinished[image.Index];
        var swapchain = _swapchain;
        var index = image.Index;
        var info = new VkPresentInfoKHR
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_PRESENT_INFO_KHR,
            waitSemaphoreCount = 1,
            pWaitSemaphores = &wait,
            swapchainCount = 1,
            pSwapchains = &swapchain,
            pImageIndices = &index,
        };
        var result = _cx.Faults.TakePresent() ?? Vk.vkQueuePresentKHR(_cx.Queue, &info);
        switch (result)
        {
            case VkResult.VK_SUCCESS:
                break;
            case VkResult.VK_SUBOPTIMAL_KHR:
                NoteSuboptimal();
                break;
            case VkResult.VK_ERROR_OUT_OF_DATE_KHR:
                // The window changed under the swapchain: the next acquire remakes it.
                _needsRecreate = true;
                break;
            case VkResult.VK_ERROR_SURFACE_LOST_KHR:
                // The OS surface is gone. Nothing can be done until the Platform Layer reports a new Surface generation; the next acquire drops what is left.
                _surfaceLost = true;
                break;
            default:
                _cx.Check(result, "presenting a swapchain image");
                break;
        }
    }

    /// <summary>A swapchain that is merely suboptimal still works; it is remade only when the surface really changed size.</summary>
    private void NoteSuboptimal()
    {
        VkSurfaceCapabilitiesKHR caps;
        var result = Vk.vkGetPhysicalDeviceSurfaceCapabilitiesKHR(_cx.Adapter.Handle, _surface, &caps);
        if (result != VkResult.VK_SUCCESS)
        {
            return;
        }

        if (caps.currentExtent.width != uint.MaxValue && (caps.currentExtent.width != _extent.width || caps.currentExtent.height != _extent.height))
        {
            _needsRecreate = true;
        }
    }

    /// <summary>Waits until the GPU is done with everything: the swapchain and surface can then be destroyed safely.</summary>
    private void Drain()
    {
        if (_cx.IsLost)
        {
            return;
        }

        PollFrames(wait: true);
        _cx.Check(Vk.vkDeviceWaitIdle(_cx.Device), "waiting for the device before remaking the swapchain");
    }

    private bool CreateSurface(NativeWindow window)
    {
        VkResult result;
        VkSurfaceKHR surface;
        var instance = _cx.Instance;
        switch (window.Kind)
        {
            case NativeWindowKind.Win32 when instance.Win32Surface:
                var win32 = new VkWin32SurfaceCreateInfoKHR
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR,
                    hinstance = window.Display,
                    hwnd = window.Window,
                };
                result = Vk.vkCreateWin32SurfaceKHR(instance.Handle, &win32, null, &surface);
                break;
            case NativeWindowKind.Xlib when instance.XlibSurface:
                var xlib = new VkXlibSurfaceCreateInfoKHR
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_XLIB_SURFACE_CREATE_INFO_KHR,
                    dpy = (void*)window.Display,
                    window = (ulong)window.Window,
                };
                result = Vk.vkCreateXlibSurfaceKHR(instance.Handle, &xlib, null, &surface);
                break;
            case NativeWindowKind.Wayland when instance.WaylandSurface:
                var wayland = new VkWaylandSurfaceCreateInfoKHR
                {
                    sType = VkStructureType.VK_STRUCTURE_TYPE_WAYLAND_SURFACE_CREATE_INFO_KHR,
                    display = (void*)window.Display,
                    surface = (void*)window.Window,
                };
                result = Vk.vkCreateWaylandSurfaceKHR(instance.Handle, &wayland, null, &surface);
                break;
            default:
                throw new InvalidOperationException($"The Vulkan instance cannot make a surface for a {window.Kind} window: its loader lacks the extension.");
        }

        if (result == VkResult.VK_ERROR_SURFACE_LOST_KHR || result == VkResult.VK_ERROR_NATIVE_WINDOW_IN_USE_KHR)
        {
            return false;
        }

        _cx.Check(result, "creating the surface");
        uint supported;
        _cx.Check(Vk.vkGetPhysicalDeviceSurfaceSupportKHR(_cx.Adapter.Handle, _cx.QueueFamily, surface, &supported), "checking presentation support");
        if (supported == 0)
        {
            Vk.vkDestroySurfaceKHR(instance.Handle, surface, null);
            return false;
        }

        _surface = surface;
        return true;
    }

    /// <summary>Destroys the swapchain and makes a new one for the current Surface. False when the Surface cannot hold one right now (a zero-size window, a lost surface).</summary>
    private bool RebuildSwapchain()
    {
        DestroySwapchain();
        _needsRecreate = false;
        _surfaceLost = false;
        if (_surface.Handle == 0 || _target is not { } target)
        {
            return false;
        }

        VkSurfaceCapabilitiesKHR caps;
        var capsResult = Vk.vkGetPhysicalDeviceSurfaceCapabilitiesKHR(_cx.Adapter.Handle, _surface, &caps);
        if (capsResult == VkResult.VK_ERROR_SURFACE_LOST_KHR)
        {
            DropSurface();
            return false;
        }

        _cx.Check(capsResult, "querying the surface");
        VkExtent2D extent;
        if (caps.currentExtent.width != uint.MaxValue)
        {
            extent = caps.currentExtent;
        }
        else
        {
            extent = new VkExtent2D
            {
                width = Math.Clamp(target.Width, caps.minImageExtent.width, caps.maxImageExtent.width),
                height = Math.Clamp(target.Height, caps.minImageExtent.height, caps.maxImageExtent.height),
            };
        }

        if (extent.width == 0 || extent.height == 0)
        {
            return false;
        }

        var (format, colorSpace) = ChooseFormat();
        var imageCount = Math.Max(caps.minImageCount + 1, 3u);
        if (caps.maxImageCount != 0)
        {
            imageCount = Math.Min(imageCount, caps.maxImageCount);
        }

        var usage = VkImageUsageFlagBits.VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT;
        if ((caps.supportedUsageFlags & VkImageUsageFlagBits.VK_IMAGE_USAGE_TRANSFER_SRC_BIT) != 0)
        {
            usage |= VkImageUsageFlagBits.VK_IMAGE_USAGE_TRANSFER_SRC_BIT;
        }

        var info = new VkSwapchainCreateInfoKHR
        {
            sType = VkStructureType.VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR,
            surface = _surface,
            minImageCount = imageCount,
            imageFormat = format,
            imageColorSpace = colorSpace,
            imageExtent = extent,
            imageArrayLayers = 1,
            imageUsage = usage,
            imageSharingMode = VkSharingMode.VK_SHARING_MODE_EXCLUSIVE,
            preTransform = caps.currentTransform,
            compositeAlpha = ChooseCompositeAlpha(caps.supportedCompositeAlpha),
            presentMode = VkPresentModeKHR.VK_PRESENT_MODE_FIFO_KHR,
            clipped = 1,
        };
        VkSwapchainKHR swapchain;
        var result = Vk.vkCreateSwapchainKHR(_cx.Device, &info, null, &swapchain);
        if (result == VkResult.VK_ERROR_SURFACE_LOST_KHR)
        {
            DropSurface();
            return false;
        }

        _cx.Check(result, "creating the swapchain");
        _swapchain = swapchain;
        _extent = extent;
        _surfaceFormat = VulkanMapping.Presentable(format);

        uint count = 0;
        _cx.Check(Vk.vkGetSwapchainImagesKHR(_cx.Device, swapchain, &count, null), "listing the swapchain images");
        _swapchainImages = new VkImage[count];
        fixed (VkImage* images = _swapchainImages)
        {
            _cx.Check(Vk.vkGetSwapchainImagesKHR(_cx.Device, swapchain, &count, images), "listing the swapchain images");
        }

        _swapchainViews = new VkImageView[count];
        _renderFinished = new VkSemaphore[count];
        for (var i = 0; i < count; i++)
        {
            _swapchainViews[i] = CreateView(_swapchainImages[i], format, VkImageAspectFlagBits.VK_IMAGE_ASPECT_COLOR_BIT, VkImageViewType.VK_IMAGE_VIEW_TYPE_2D, 0, 1, 0, 1);
            _renderFinished[i] = CreateSemaphore();
        }

        _acquireSemaphores = new VkSemaphore[MaxFramesInFlight + 1];
        for (var i = 0; i < _acquireSemaphores.Length; i++)
        {
            _acquireSemaphores[i] = CreateSemaphore();
        }

        _acquireCursor = 0;
        return true;
    }

    private (VkFormat Format, VkColorSpaceKHR ColorSpace) ChooseFormat()
    {
        uint count = 0;
        _cx.Check(Vk.vkGetPhysicalDeviceSurfaceFormatsKHR(_cx.Adapter.Handle, _surface, &count, null), "listing the surface formats");
        var formats = new VkSurfaceFormatKHR[count];
        fixed (VkSurfaceFormatKHR* p = formats)
        {
            _cx.Check(Vk.vkGetPhysicalDeviceSurfaceFormatsKHR(_cx.Adapter.Handle, _surface, &count, p), "listing the surface formats");
        }

        VkFormat[] preferred =
        [
            VkFormat.VK_FORMAT_B8G8R8A8_UNORM,
            VkFormat.VK_FORMAT_R8G8B8A8_UNORM,
            VkFormat.VK_FORMAT_B8G8R8A8_SRGB,
            VkFormat.VK_FORMAT_R8G8B8A8_SRGB,
        ];
        foreach (var want in preferred)
        {
            foreach (var have in formats)
            {
                if (have.format == want && have.colorSpace == VkColorSpaceKHR.VK_COLOR_SPACE_SRGB_NONLINEAR_KHR)
                {
                    return (have.format, have.colorSpace);
                }
            }
        }

        throw new InvalidOperationException($"The surface of '{_cx.Adapter.Name}' offers none of the 8-bit RGBA or BGRA formats the Backend presents.");
    }

    private static VkCompositeAlphaFlagBitsKHR ChooseCompositeAlpha(VkCompositeAlphaFlagBitsKHR supported)
    {
        VkCompositeAlphaFlagBitsKHR[] order =
        [
            VkCompositeAlphaFlagBitsKHR.VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR,
            VkCompositeAlphaFlagBitsKHR.VK_COMPOSITE_ALPHA_PRE_MULTIPLIED_BIT_KHR,
            VkCompositeAlphaFlagBitsKHR.VK_COMPOSITE_ALPHA_POST_MULTIPLIED_BIT_KHR,
            VkCompositeAlphaFlagBitsKHR.VK_COMPOSITE_ALPHA_INHERIT_BIT_KHR,
        ];
        foreach (var candidate in order)
        {
            if ((supported & candidate) != 0)
            {
                return candidate;
            }
        }

        return VkCompositeAlphaFlagBitsKHR.VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR;
    }

    private VkSemaphore CreateSemaphore()
    {
        var info = new VkSemaphoreCreateInfo { sType = VkStructureType.VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO };
        VkSemaphore semaphore;
        _cx.Check(Vk.vkCreateSemaphore(_cx.Device, &info, null, &semaphore), "creating a semaphore");
        return semaphore;
    }

    /// <summary>Destroys the swapchain with its views and semaphores. The GPU must be idle.</summary>
    private void DestroySwapchain()
    {
        _acquired = null;
        foreach (var view in _swapchainViews)
        {
            Vk.vkDestroyImageView(_cx.Device, view, null);
        }

        foreach (var semaphore in _renderFinished)
        {
            Vk.vkDestroySemaphore(_cx.Device, semaphore, null);
        }

        foreach (var semaphore in _acquireSemaphores)
        {
            Vk.vkDestroySemaphore(_cx.Device, semaphore, null);
        }

        _swapchainViews = [];
        _renderFinished = [];
        _acquireSemaphores = [];
        _swapchainImages = [];
        if (_swapchain.Handle != 0)
        {
            Vk.vkDestroySwapchainKHR(_cx.Device, _swapchain, null);
            _swapchain = default;
        }
    }

    /// <summary>Drops the swapchain and the surface, so the OS can free the window's native resources. The Surface can be configured again afterwards.</summary>
    private void DropSurface()
    {
        Drain();
        DestroySwapchain();
        if (_surface.Handle != 0)
        {
            Vk.vkDestroySurfaceKHR(_cx.Instance.Handle, _surface, null);
            _surface = default;
        }

        _target = null;
        _needsRecreate = false;
        _surfaceLost = false;
    }

    private void TearDownPresentation()
    {
        DestroySwapchain();
        if (_surface.Handle != 0)
        {
            Vk.vkDestroySurfaceKHR(_cx.Instance.Handle, _surface, null);
            _surface = default;
        }
    }
}
