using System;
using DotNetGE.Ecs;

namespace DotNetGE.Core.Cases;

/// <summary>One Component type seen through the public API without a generic parameter, so the random operations can pick a type by number.</summary>
internal abstract class ComponentOps
{
    /// <summary>Keeps only the bits of a random value this type can store and read back exactly.</summary>
    public abstract long Normalize(long seed);

    public abstract bool IsTag { get; }

    public abstract void Add(World world, Entity entity, long value);

    public abstract void Add(CommandBuffer buffer, Entity entity, long value);

    public abstract bool Remove(World world, Entity entity);

    public abstract void Remove(CommandBuffer buffer, Entity entity);

    public abstract bool Has(World world, Entity entity);

    /// <summary>Reads the stored value back as the number it was made from; a value with an inconsistent field reads as -1.</summary>
    public abstract long Read(World world, Entity entity);

    /// <summary>Overwrites the stored value in place through the reference <see cref="World.Get{T}"/> returns, with a value different from <paramref name="value"/>.</summary>
    public abstract void Corrupt(World world, Entity entity);

    public abstract ComponentDescriptor Descriptor { get; }

    public static readonly ComponentOps[] All =
    [
        new Ops<Position>(0xFFFFF, p => new Position { X = (int)p, Y = (int)p * 3 }, v => v.Y == v.X * 3 ? v.X : -1),
        new Ops<Velocity>(0xFFFFF, p => new Velocity { Dx = p, Dy = p + 1, Dz = p + 2 }, v => v.Dy == v.Dx + 1 && v.Dz == v.Dx + 2 ? (long)v.Dx : -1),
        new Ops<Health>(0xFFFFF, p => new Health { Value = (int)p }, v => v.Value),
        new Ops<Small>(0xFF, p => new Small { Value = (byte)p }, v => v.Value),
        new Ops<Payload>(0xFFFFF, MakePayload, ReadPayload),
        new Ops<Marker>(0, null, null),
        new Ops<Frozen>(0, null, null),
    ];

    private static Payload MakePayload(long p) => new() { A0 = p, A1 = p + 1, A2 = p + 2, A3 = p + 3, A4 = p + 4, A5 = p + 5, A6 = p + 6, A7 = p + 7 };

    private static long ReadPayload(Payload v) =>
        v.A1 == v.A0 + 1 && v.A2 == v.A0 + 2 && v.A3 == v.A0 + 3 && v.A4 == v.A0 + 4 && v.A5 == v.A0 + 5 && v.A6 == v.A0 + 6 && v.A7 == v.A0 + 7 ? v.A0 : -1;

    private sealed class Ops<T> : ComponentOps
        where T : unmanaged, IComponent
    {
        private readonly long _mask;
        private readonly Func<long, T>? _make;
        private readonly Func<T, long>? _read;

        public Ops(long mask, Func<long, T>? make, Func<T, long>? read)
        {
            _mask = mask;
            _make = make;
            _read = read;
        }

        public override ComponentDescriptor Descriptor => T.Descriptor;

        public override bool IsTag => T.Descriptor.IsTag;

        public override long Normalize(long seed) => seed & _mask;

        public override void Add(World world, Entity entity, long value)
        {
            if (IsTag)
            {
                world.Add<T>(entity);
            }
            else
            {
                world.Add(entity, _make!(value));
            }
        }

        public override void Add(CommandBuffer buffer, Entity entity, long value)
        {
            if (IsTag)
            {
                buffer.Add<T>(entity);
            }
            else
            {
                buffer.Add(entity, _make!(value));
            }
        }

        public override bool Remove(World world, Entity entity) => world.Remove<T>(entity);

        public override void Remove(CommandBuffer buffer, Entity entity) => buffer.Remove<T>(entity);

        public override bool Has(World world, Entity entity) => world.Has<T>(entity);

        public override long Read(World world, Entity entity) => IsTag ? 0 : _read!(world.Get<T>(entity));

        public override void Corrupt(World world, Entity entity)
        {
            var current = Read(world, entity);
            world.Add(entity, _make!(current + 1));
        }
    }
}
