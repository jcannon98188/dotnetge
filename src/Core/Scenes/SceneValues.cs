using System;
using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Scenes;

/// <summary>A field value converted for storing: the bits of a scalar, or the text or Entity name a baked Scene or a spawn still has to resolve.</summary>
internal readonly struct ConvertedValue
{
    public ConvertedValue(ulong bits, string? text = null)
    {
        Bits = bits;
        Text = text;
    }

    /// <summary>The little-endian bits written into the field (the Asset Id for an Asset Reference, the handle for a live Entity).</summary>
    public ulong Bits { get; }

    /// <summary>For an Entity field the local name of the Entity, for a text field the text; null when the value is none or is plain bits.</summary>
    public string? Text { get; }
}

/// <summary>One field value as it is stored in a baked Scene: where it goes and what it is, with a payload whose meaning depends on the kind.</summary>
internal readonly struct FieldWrite
{
    public FieldWrite(int offset, int size, ComponentFieldKind kind, ulong payload)
    {
        Offset = offset;
        Size = size;
        Kind = kind;
        Payload = payload;
    }

    public int Offset { get; }

    public int Size { get; }

    public ComponentFieldKind Kind { get; }

    /// <summary>The bits of a scalar or Asset Reference; for an Entity field the ordinal of the node plus one (0 is the null Entity); for a text field the index of the string plus one (0 is no text).</summary>
    public ulong Payload { get; }
}

internal static class SceneValues
{
    /// <summary>Converts <paramref name="value"/> for <paramref name="field"/>, or says why it does not fit.</summary>
    public static bool TryConvert(in ComponentField field, SceneValue value, bool allowLiveEntity, out ConvertedValue result, out string error)
    {
        result = default;
        error = string.Empty;
        switch (field.Kind)
        {
            case ComponentFieldKind.Bool:
                if (value.Kind != SceneValueKind.Bool)
                {
                    error = "expected true or false";
                    return false;
                }

                result = new ConvertedValue(value.Bool ? 1UL : 0UL);
                return true;

            case ComponentFieldKind.Int8:
                return TrySigned(value, sbyte.MinValue, sbyte.MaxValue, out result, out error);
            case ComponentFieldKind.Int16:
                return TrySigned(value, short.MinValue, short.MaxValue, out result, out error);
            case ComponentFieldKind.Int32:
                return TrySigned(value, int.MinValue, int.MaxValue, out result, out error);
            case ComponentFieldKind.Int64:
                return TrySigned(value, long.MinValue, long.MaxValue, out result, out error);
            case ComponentFieldKind.UInt8:
                return TryUnsigned(value, byte.MaxValue, out result, out error);
            case ComponentFieldKind.UInt16:
                return TryUnsigned(value, ushort.MaxValue, out result, out error);
            case ComponentFieldKind.UInt32:
                return TryUnsigned(value, uint.MaxValue, out result, out error);
            case ComponentFieldKind.UInt64:
                return TryUnsigned(value, ulong.MaxValue, out result, out error);

            case ComponentFieldKind.Single:
            case ComponentFieldKind.Double:
                if (value.Kind is not (SceneValueKind.Integer or SceneValueKind.Unsigned or SceneValueKind.Float))
                {
                    error = "expected a number";
                    return false;
                }

                var number = value.Float;
                if (!double.IsFinite(number) || (field.Kind == ComponentFieldKind.Single && !float.IsFinite((float)number)))
                {
                    error = "the number is not finite in the field's type";
                    return false;
                }

                result = new ConvertedValue(field.Kind == ComponentFieldKind.Single ? BitConverter.SingleToUInt32Bits((float)number) : BitConverter.DoubleToUInt64Bits(number));
                return true;

            case ComponentFieldKind.Entity:
                switch (value.Kind)
                {
                    case SceneValueKind.Null:
                        return true;
                    case SceneValueKind.String:
                        result = new ConvertedValue(0, value.Text);
                        return true;
                    case SceneValueKind.Entity when allowLiveEntity:
                        result = new ConvertedValue(unchecked((ulong)value.Integer));
                        return true;
                    default:
                        error = "expected the name of an Entity of the Scene, or null";
                        return false;
                }

            case ComponentFieldKind.AssetRef:
                switch (value.Kind)
                {
                    case SceneValueKind.Null:
                        return true;
                    case SceneValueKind.String:
                        return TryAssetId(value.Text, out result, out error);
                    case SceneValueKind.Integer when value.Integer >= 0:
                    case SceneValueKind.Unsigned:
                        result = new ConvertedValue(unchecked((ulong)value.Integer));
                        return true;
                    default:
                        error = "expected the path of an Asset, or null";
                        return false;
                }

            case ComponentFieldKind.TextHandle:
                switch (value.Kind)
                {
                    case SceneValueKind.Null:
                        return true;
                    case SceneValueKind.String:
                        result = new ConvertedValue(0, value.Text);
                        return true;
                    default:
                        error = "expected a text, or null";
                        return false;
                }

            default:
                error = "the field's type is not one a Scene can set";
                return false;
        }
    }

    /// <summary>Writes the low <paramref name="size"/> bytes of <paramref name="bits"/>, little-endian, at <paramref name="target"/>.</summary>
    public static unsafe void WriteBits(byte* target, int size, ulong bits)
    {
        for (var i = 0; i < size; i++)
        {
            target[i] = (byte)(bits >> (8 * i));
        }
    }

    /// <summary>Reads <paramref name="size"/> bytes at <paramref name="source"/> as an unsigned little-endian number.</summary>
    public static ulong ReadBits(ReadOnlySpan<byte> source, int size)
    {
        ulong bits = 0;
        for (var i = 0; i < size; i++)
        {
            bits |= (ulong)source[i] << (8 * i);
        }

        return bits;
    }

    private static bool TrySigned(SceneValue value, long min, long max, out ConvertedValue result, out string error)
    {
        result = default;
        error = string.Empty;
        if (value.Kind != SceneValueKind.Integer)
        {
            error = "expected a whole number";
            return false;
        }

        if (value.Integer < min || value.Integer > max)
        {
            error = $"{value.Integer} does not fit the field (it holds {min} to {max})";
            return false;
        }

        result = new ConvertedValue(unchecked((ulong)value.Integer));
        return true;
    }

    private static bool TryUnsigned(SceneValue value, ulong max, out ConvertedValue result, out string error)
    {
        result = default;
        error = string.Empty;
        ulong number;
        switch (value.Kind)
        {
            case SceneValueKind.Integer when value.Integer >= 0:
                number = (ulong)value.Integer;
                break;
            case SceneValueKind.Unsigned:
                number = unchecked((ulong)value.Integer);
                break;
            case SceneValueKind.Integer:
                error = $"{value.Integer} does not fit the field (it holds 0 to {max})";
                return false;
            default:
                error = "expected a whole number";
                return false;
        }

        if (number > max)
        {
            error = $"{number} does not fit the field (it holds 0 to {max})";
            return false;
        }

        result = new ConvertedValue(number);
        return true;
    }

    private static bool TryAssetId(string text, out ConvertedValue result, out string error)
    {
        result = default;
        string? fragment = null;
        var path = text;
        var hash = text.IndexOf(AssetPaths.FragmentSeparator, StringComparison.Ordinal);
        if (hash >= 0)
        {
            path = text[..hash];
            fragment = text[(hash + 1)..];
        }

        var normalized = AssetPaths.Normalize(path);
        error = AssetPaths.Validate(normalized) ?? string.Empty;
        if (error.Length > 0)
        {
            error = $"'{text}' is not a valid Asset path: {error}";
            return false;
        }

        result = new ConvertedValue(AssetPaths.Hash(normalized, fragment));
        return true;
    }
}
