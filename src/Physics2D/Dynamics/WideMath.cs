// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// The four wide "SIMD" float type of contact_solver.c as a generic backend: one scalar implementation (four floats) and one Vector128 implementation.
// Both implement exactly the operations of b2FloatW (SSE2/AVX2 flavour): no fused multiply add, _mm_min_ps/_mm_max_ps operand order, mask blend through bit selection.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace DotNetGE.Physics2D;

/// <summary>Four floats stored inline (one lane value per contact of a wide constraint).</summary>
[InlineArray(4)]
internal struct F4
{
    private float _element0;
}

/// <summary>Four ints stored inline (the body indices of the lanes).</summary>
[InlineArray(4)]
internal struct Int4
{
    private int _element0;
}

/// <summary>The operations of b2FloatW. Implemented by <see cref="ScalarW"/> and <see cref="VectorW"/>; the contact kernels are generic over the implementation so both run the same source.</summary>
internal interface IFloatW<T>
    where T : struct, IFloatW<T>
{
    static abstract T Zero { get; }

    static abstract T Splat(float value);

    static abstract T Create(float a, float b, float c, float d);

    static abstract T Load(in F4 value);

    static abstract void Store(ref F4 destination, T value);

    static abstract float GetLane(T value, int lane);

    /// <summary>a + b</summary>
    static abstract T Add(T a, T b);

    /// <summary>a - b</summary>
    static abstract T Sub(T a, T b);

    /// <summary>a * b</summary>
    static abstract T Mul(T a, T b);

    /// <summary>a + b * c, as an unfused multiply followed by an add.</summary>
    static abstract T MulAdd(T a, T b, T c);

    /// <summary>a - b * c, as an unfused multiply followed by a subtract.</summary>
    static abstract T MulSub(T a, T b, T c);

    /// <summary>a &lt; b ? a : b per lane (_mm_min_ps).</summary>
    static abstract T Min(T a, T b);

    /// <summary>a &gt; b ? a : b per lane (_mm_max_ps).</summary>
    static abstract T Max(T a, T b);

    /// <summary>max(-b, min(a, b)) (b2SymClampW).</summary>
    static abstract T SymClamp(T a, T b);

    static abstract T Or(T a, T b);

    /// <summary>All ones lanes where a &gt; b.</summary>
    static abstract T GreaterThan(T a, T b);

    /// <summary>All ones lanes where a == b.</summary>
    static abstract T EqualTo(T a, T b);

    static abstract bool AllZero(T a);

    /// <summary>mask ? b : a per lane.</summary>
    static abstract T Blend(T a, T b, T mask);
}

/// <summary>Four floats computed one lane at a time.</summary>
internal readonly struct ScalarW : IFloatW<ScalarW>
{
    private static readonly float s_ones = BitConverter.Int32BitsToSingle(-1);

    private readonly float _x;
    private readonly float _y;
    private readonly float _z;
    private readonly float _w;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ScalarW(float x, float y, float z, float w)
    {
        _x = x;
        _y = y;
        _z = z;
        _w = w;
    }

    public static ScalarW Zero
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => default;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW Splat(float value) => new(value, value, value, value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW Create(float a, float b, float c, float d) => new(a, b, c, d);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW Load(in F4 value) => new(value[0], value[1], value[2], value[3]);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(ref F4 destination, ScalarW value)
    {
        destination[0] = value._x;
        destination[1] = value._y;
        destination[2] = value._z;
        destination[3] = value._w;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float GetLane(ScalarW value, int lane)
    {
        switch (lane)
        {
            case 0:
                return value._x;
            case 1:
                return value._y;
            case 2:
                return value._z;
            default:
                return value._w;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW Add(ScalarW a, ScalarW b) => new(a._x + b._x, a._y + b._y, a._z + b._z, a._w + b._w);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW Sub(ScalarW a, ScalarW b) => new(a._x - b._x, a._y - b._y, a._z - b._z, a._w - b._w);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW Mul(ScalarW a, ScalarW b) => new(a._x * b._x, a._y * b._y, a._z * b._z, a._w * b._w);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW MulAdd(ScalarW a, ScalarW b, ScalarW c)
    {
        float px = b._x * c._x;
        float py = b._y * c._y;
        float pz = b._z * c._z;
        float pw = b._w * c._w;
        return new(a._x + px, a._y + py, a._z + pz, a._w + pw);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW MulSub(ScalarW a, ScalarW b, ScalarW c)
    {
        float px = b._x * c._x;
        float py = b._y * c._y;
        float pz = b._z * c._z;
        float pw = b._w * c._w;
        return new(a._x - px, a._y - py, a._z - pz, a._w - pw);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float MinF(float a, float b) => a < b ? a : b;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float MaxF(float a, float b) => a > b ? a : b;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW Min(ScalarW a, ScalarW b) => new(MinF(a._x, b._x), MinF(a._y, b._y), MinF(a._z, b._z), MinF(a._w, b._w));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW Max(ScalarW a, ScalarW b) => new(MaxF(a._x, b._x), MaxF(a._y, b._y), MaxF(a._z, b._z), MaxF(a._w, b._w));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW SymClamp(ScalarW a, ScalarW b)
    {
        ScalarW nb = Sub(default, b);
        return Max(nb, Min(a, b));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float OrF(float a, float b) => BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(a) | BitConverter.SingleToInt32Bits(b));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW Or(ScalarW a, ScalarW b) => new(OrF(a._x, b._x), OrF(a._y, b._y), OrF(a._z, b._z), OrF(a._w, b._w));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW GreaterThan(ScalarW a, ScalarW b) =>
        new(a._x > b._x ? s_ones : 0.0f, a._y > b._y ? s_ones : 0.0f, a._z > b._z ? s_ones : 0.0f, a._w > b._w ? s_ones : 0.0f);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW EqualTo(ScalarW a, ScalarW b) =>
        new(a._x == b._x ? s_ones : 0.0f, a._y == b._y ? s_ones : 0.0f, a._z == b._z ? s_ones : 0.0f, a._w == b._w ? s_ones : 0.0f);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool AllZero(ScalarW a) => a._x == 0.0f && a._y == 0.0f && a._z == 0.0f && a._w == 0.0f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float BlendF(float a, float b, float mask)
    {
        int m = BitConverter.SingleToInt32Bits(mask);
        return BitConverter.Int32BitsToSingle((m & BitConverter.SingleToInt32Bits(b)) | (~m & BitConverter.SingleToInt32Bits(a)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ScalarW Blend(ScalarW a, ScalarW b, ScalarW mask) =>
        new(BlendF(a._x, b._x, mask._x), BlendF(a._y, b._y, mask._y), BlendF(a._z, b._z, mask._z), BlendF(a._w, b._w, mask._w));
}

/// <summary>Four floats in a Vector128. The portable Vector128 operations are used so the same code runs on every platform; the min and max of the SSE operand order are rebuilt from compare and select.</summary>
internal readonly struct VectorW : IFloatW<VectorW>
{
    private readonly Vector128<float> _v;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private VectorW(Vector128<float> v) => _v = v;

    public static VectorW Zero
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => default;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW Splat(float value) => new(Vector128.Create(value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW Create(float a, float b, float c, float d) => new(Vector128.Create(a, b, c, d));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW Load(in F4 value) => new(Unsafe.ReadUnaligned<Vector128<float>>(ref Unsafe.As<F4, byte>(ref Unsafe.AsRef(in value))));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(ref F4 destination, VectorW value) => Unsafe.WriteUnaligned(ref Unsafe.As<F4, byte>(ref destination), value._v);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float GetLane(VectorW value, int lane) => value._v.GetElement(lane);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW Add(VectorW a, VectorW b) => new(a._v + b._v);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW Sub(VectorW a, VectorW b) => new(a._v - b._v);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW Mul(VectorW a, VectorW b) => new(a._v * b._v);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW MulAdd(VectorW a, VectorW b, VectorW c) => new(a._v + (b._v * c._v));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW MulSub(VectorW a, VectorW b, VectorW c) => new(a._v - (b._v * c._v));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW Min(VectorW a, VectorW b) => new(Vector128.ConditionalSelect(Vector128.LessThan(a._v, b._v), a._v, b._v));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW Max(VectorW a, VectorW b) => new(Vector128.ConditionalSelect(Vector128.GreaterThan(a._v, b._v), a._v, b._v));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW SymClamp(VectorW a, VectorW b)
    {
        VectorW nb = Sub(default, b);
        return Max(nb, Min(a, b));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW Or(VectorW a, VectorW b) => new(a._v | b._v);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW GreaterThan(VectorW a, VectorW b) => new(Vector128.GreaterThan(a._v, b._v));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW EqualTo(VectorW a, VectorW b) => new(Vector128.Equals(a._v, b._v));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool AllZero(VectorW a) => Vector128.Equals(a._v, Vector128<float>.Zero).ExtractMostSignificantBits() == 0xFu;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static VectorW Blend(VectorW a, VectorW b, VectorW mask) => new(Vector128.ConditionalSelect(mask._v, b._v, a._v));
}
