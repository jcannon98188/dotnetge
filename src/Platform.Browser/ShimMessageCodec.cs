using System;
using System.Buffers.Binary;

namespace DotNetGE.Platform.Browser;

/// <summary>The kinds of lifecycle and Surface message the Shim sends the Worker Host (ADR 0021). Append-only.</summary>
[UnstableApi]
public enum ShimMessageKind
{
    /// <summary>The canvas changed size or scale: <see cref="ShimMessage.Width"/>, <see cref="ShimMessage.Height"/> in physical pixels and <see cref="ShimMessage.Scale"/>.</summary>
    Surface = 1,

    /// <summary>The page is going away or hidden: the Game gets one final Suspending Frame (ADR 0033).</summary>
    Suspend = 2,

    /// <summary>The page is visible again: Frames resume, the first with a Resumed event.</summary>
    Resume = 3,
}

/// <summary>One decoded lifecycle or Surface message; the size fields are meaningful only for <see cref="ShimMessageKind.Surface"/>.</summary>
/// <param name="Kind">What changed.</param>
/// <param name="Width">The new width in physical pixels.</param>
/// <param name="Height">The new height in physical pixels.</param>
/// <param name="Scale">Physical pixels per logical pixel.</param>
[UnstableApi]
public readonly record struct ShimMessage(ShimMessageKind Kind, int Width, int Height, float Scale);

/// <summary>
/// The binary layout of the lifecycle channel (ADR 0021): <c>u32 channel = 2, u32 kind</c>, then for a Surface message
/// <c>i32 width, i32 height, f32 scale</c> (20 bytes in all); Suspend and Resume are 8 bytes. Little-endian. The decoder is strict and never throws.
/// </summary>
[UnstableApi]
public static class ShimMessageCodec
{
    /// <summary>A Surface message.</summary>
    public static byte[] EncodeSurface(int width, int height, float scale)
    {
        var bytes = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, BrowserProtocol.LifecycleChannel);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)ShimMessageKind.Surface);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), height);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(16), scale);
        return bytes;
    }

    /// <summary>A Suspend message.</summary>
    public static byte[] EncodeSuspend() => Simple(ShimMessageKind.Suspend);

    /// <summary>A Resume message.</summary>
    public static byte[] EncodeResume() => Simple(ShimMessageKind.Resume);

    /// <summary>Decodes a message, or returns false when it is not exactly a valid lifecycle message (wrong channel, unknown kind, wrong length, a negative size or a scale that is not a positive number).</summary>
    public static bool TryDecode(ReadOnlySpan<byte> message, out ShimMessage decoded)
    {
        decoded = default;
        if (message.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(message) != BrowserProtocol.LifecycleChannel)
        {
            return false;
        }

        switch ((ShimMessageKind)BinaryPrimitives.ReadUInt32LittleEndian(message[4..]))
        {
            case ShimMessageKind.Surface when message.Length == 20:
                var width = BinaryPrimitives.ReadInt32LittleEndian(message[8..]);
                var height = BinaryPrimitives.ReadInt32LittleEndian(message[12..]);
                var scale = BinaryPrimitives.ReadSingleLittleEndian(message[16..]);
                if (width < 0 || height < 0 || !(scale > 0f) || float.IsInfinity(scale))
                {
                    return false;
                }

                decoded = new ShimMessage(ShimMessageKind.Surface, width, height, scale);
                return true;
            case ShimMessageKind.Suspend when message.Length == 8:
                decoded = new ShimMessage(ShimMessageKind.Suspend, 0, 0, 0f);
                return true;
            case ShimMessageKind.Resume when message.Length == 8:
                decoded = new ShimMessage(ShimMessageKind.Resume, 0, 0, 0f);
                return true;
            default:
                return false;
        }
    }

    private static byte[] Simple(ShimMessageKind kind)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, BrowserProtocol.LifecycleChannel);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)kind);
        return bytes;
    }
}
