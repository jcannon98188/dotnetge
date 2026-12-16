using System;
using System.Linq;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.Null;
using DotNetGE.Testing.Cases;
using TextureUsage = DotNetGE.Rhi.TextureUsage;

namespace DotNetGE.Graphics.Cases;

/// <summary>The pool of render targets that live for part of a frame (ADR 0010): a returned texture is the next renter's, and one nobody rents any more goes away.</summary>
public static class TransientTexturePoolCases
{
    private const TextureUsage Target = TextureUsage.RenderAttachment | TextureUsage.TextureBinding;

    private static (Device Device, NullBackend Backend) Make()
    {
        var backend = new NullBackend();
        return (DeviceFactory.Create(backend), backend);
    }

    [Case]
    public static void A_returned_texture_is_handed_to_the_next_renter_of_the_same_description()
    {
        var (device, backend) = Make();
        using var pool = new TransientTexturePool(device);

        var first = pool.Rent(64, 32, TextureFormat.Depth32Float, Target);
        pool.Return(first);
        var second = pool.Rent(64, 32, TextureFormat.Depth32Float, Target);

        Assert.Equal(first, second);
        Assert.Equal(1, pool.Count);
        device.EndFrame();
        Assert.Equal(1, backend.Frames.SelectMany(f => f.Of(Opcode.CreateTexture)).Count());
    }

    [Case]
    public static void A_texture_that_is_still_rented_or_that_differs_is_not_handed_out_again()
    {
        var (device, _) = Make();
        using var pool = new TransientTexturePool(device);

        var held = pool.Rent(64, 32, TextureFormat.Depth32Float, Target);
        var other = pool.Rent(64, 32, TextureFormat.Depth32Float, Target);
        pool.Return(other);
        var wider = pool.Rent(128, 32, TextureFormat.Depth32Float, Target);
        var otherFormat = pool.Rent(64, 32, TextureFormat.R32Float, Target);

        Assert.True(held != other && wider != other && otherFormat != other, "each differing request gets its own texture");
        Assert.Equal(4, pool.Count);
        Assert.Equal(3, pool.RentedCount);
    }

    [Case]
    public static void A_texture_nobody_rents_is_destroyed_after_the_configured_number_of_frames()
    {
        var (device, backend) = Make();
        using var pool = new TransientTexturePool(device, framesBeforeEviction: 2);
        var texture = pool.Rent(8, 8, TextureFormat.Rgba8Unorm, Target);
        pool.Return(texture);

        pool.EndFrame();
        pool.EndFrame();
        Assert.Equal(1, pool.Count);
        pool.EndFrame();

        Assert.Equal(0, pool.Count);
        for (var i = 0; i <= device.FramesInFlight; i++)
        {
            device.EndFrame();
        }

        Assert.Equal(1, backend.Frames.SelectMany(f => f.Of(Opcode.DestroyTexture)).Count());
    }

    [Case]
    public static void A_rented_texture_is_never_evicted_and_returning_a_stranger_is_refused()
    {
        var (device, _) = Make();
        using var pool = new TransientTexturePool(device, framesBeforeEviction: 0);
        var texture = pool.Rent(8, 8, TextureFormat.Rgba8Unorm, Target);

        for (var i = 0; i < 5; i++)
        {
            pool.EndFrame();
        }

        Assert.Equal(1, pool.Count);
        pool.Return(texture);
        Assert.Throws<InvalidOperationException>(() => pool.Return(texture));
        Assert.Throws<InvalidOperationException>(() => pool.Return(device.CreateTexture(new TextureDescriptor(4, 4, TextureFormat.Rgba8Unorm, Target))));
    }
}
